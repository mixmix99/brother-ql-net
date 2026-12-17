using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for reading the status packet of Brother printers (StatusParser).
	/// </summary>
	public class StatusParserTests
	{
		#region Constants + Static Fields

		/// <summary>
		/// Read from the real printer: 38 mm endless tape, ready.
		/// </summary>
		private const string ReadyPacket = "8020423444300000" + "0000260A00001300" + "0000000000000000" + "0000000000000000";

		#endregion

		#region Public Methods

		#region Parse_ErrorBits

		/// <summary>
		/// Ensures each error bit is reported as its error once, also when the packet is not marked as an error.
		/// </summary>
		[Theory]
		[InlineData(8, 0x01, PrinterError.NoMedia)]
		[InlineData(8, 0x04, PrinterError.CutterJam)]
		[InlineData(9, 0x01, PrinterError.WrongMedia)]
		[InlineData(9, 0x02, PrinterError.Communication)]
		[InlineData(9, 0x04, PrinterError.Communication)]
		[InlineData(9, 0x06, PrinterError.Communication)]
		[InlineData(9, 0x10, PrinterError.CoverOpen)]
		[InlineData(9, 0x40, PrinterError.MediaCannotBeFed)]
		[InlineData(9, 0x80, PrinterError.System)]
		public void Parse_ErrorBits(int offset, byte value, PrinterError expected)
		{
			Assert.Equal([expected], StatusParser.Parse(CreatePacket((offset, value)))!.Errors);
			Assert.Equal([expected], StatusParser.Parse(CreatePacket((offset, value), (18, 0x02)))!.Errors);
		}

		#endregion

		#region Parse_ErrorWithoutKnownBit_IsUnknown

		/// <summary>
		/// Ensures an error without a known reason is still reported.
		/// </summary>
		[Theory]
		[InlineData(0x00)]
		[InlineData(0x20)]
		[InlineData(0x40)]
		public void Parse_ErrorWithoutKnownBit_IsUnknown(byte error1)
		{
			Assert.Equal([PrinterError.Unknown], StatusParser.Parse(CreatePacket((8, error1), (18, 0x02)))!.Errors);
		}

		#endregion

		#region Parse_MediaTypes

		/// <summary>
		/// Ensures both generations of media codes are read, together with width and length.
		/// </summary>
		[Theory]
		[InlineData(0x00, null)]
		[InlineData(0x0A, MediaType.Endless)]
		[InlineData(0x4A, MediaType.Endless)]
		[InlineData(0x0B, MediaType.DieCut)]
		[InlineData(0x4B, MediaType.DieCut)]
		[InlineData(0x77, null)]
		public void Parse_MediaTypes(byte code, MediaType? expected)
		{
			var status = StatusParser.Parse(CreatePacket((10, 29), (11, code), (17, 90)));

			Assert.Equal(expected, status!.MediaType);
			Assert.Equal(29, status.MediaWidthMm);
			Assert.Equal(90, status.MediaLengthMm);
		}

		#endregion

		#region Parse_NoStatusPacket_ReturnsNull

		/// <summary>
		/// Ensures anything else than a status packet is refused.
		/// </summary>
		[Fact]
		public void Parse_NoStatusPacket_ReturnsNull()
		{
			Assert.Null(StatusParser.Parse(null));
			Assert.Null(StatusParser.Parse([]));
			Assert.Null(StatusParser.Parse(CreatePacket()[..31]));
			Assert.Null(StatusParser.Parse([.. CreatePacket(), 0]));
			Assert.Null(StatusParser.Parse(CreatePacket((0, 0x81))));
			Assert.Null(StatusParser.Parse(CreatePacket((1, 0x21))));
			Assert.Null(StatusParser.Parse(CreatePacket((2, 0x43))));
		}

		#endregion

		#region Parse_Printing

		/// <summary>
		/// Ensures the printing phase is recognised.
		/// </summary>
		[Fact]
		public void Parse_Printing()
		{
			Assert.True(StatusParser.Parse(CreatePacket((18, 0x06), (19, 0x01)))!.IsPrinting);
		}

		#endregion

		#region Parse_RealPacket

		/// <summary>
		/// Ensures the packet of the real printer is read: ready with a 38 mm endless roll, which is supported.
		/// </summary>
		[Fact]
		public void Parse_RealPacket()
		{
			var status = StatusParser.Parse(CreatePacket());

			Assert.NotNull(status);
			Assert.Equal(38, status.MediaWidthMm);
			Assert.Equal(0, status.MediaLengthMm);
			Assert.Equal(MediaType.Endless, status.MediaType);
			Assert.Empty(status.Errors);
			Assert.False(status.IsPrinting);
			Assert.Equal(413, LabelRoll.Find(status)?.PrintablePins);
		}

		#endregion

		#region Parse_SeveralErrors

		/// <summary>
		/// Ensures all errors are listed when there are several.
		/// </summary>
		[Fact]
		public void Parse_SeveralErrors()
		{
			Assert.Equal([PrinterError.NoMedia, PrinterError.CoverOpen], StatusParser.Parse(CreatePacket((8, 0x01), (9, 0x10), (18, 0x02)))!.Errors);
		}

		#endregion

		#endregion

		#region Private Methods

		#region CreatePacket

		/// <summary>
		/// Creates the packet of the real printer with some bytes changed.
		/// </summary>
		private static byte[] CreatePacket(params (int Offset, byte Value)[] changes)
		{
			var packet = Convert.FromHexString(ReadyPacket);
			foreach (var (offset, value) in changes) packet[offset] = value;

			return packet;
		}

		#endregion

		#endregion
	}
}
