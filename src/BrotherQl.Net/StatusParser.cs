namespace BrotherQl
{
	/// <summary>
	/// Reads the 32-byte status packet of Brother QL printers.
	/// </summary>
	internal static class StatusParser
	{
		#region Constants + Static Fields

		/// <summary>
		/// Length of a status packet.
		/// </summary>
		public const int PacketLength = 32;

		private const int Error1Offset = 8;

		private const int Error2Offset = 9;

		private const int MediaLengthOffset = 17;

		private const int MediaTypeOffset = 11;

		private const int MediaWidthOffset = 10;

		private const int PhaseOffset = 19;

		private const byte PhasePrinting = 0x01;

		private const int StatusTypeOffset = 18;

		private const byte StatusTypeError = 0x02;

		/// <summary>
		/// Bits of the two error bytes and what they mean. Bits the manual marks as unused are left out.
		/// </summary>
		private static readonly (int Offset, byte Mask, PrinterError Error)[] ErrorBits =
		[
			(Error1Offset, 0x01, PrinterError.NoMedia),
			(Error1Offset, 0x04, PrinterError.CutterJam),
			(Error2Offset, 0x01, PrinterError.WrongMedia),
			(Error2Offset, 0x02, PrinterError.Communication),
			(Error2Offset, 0x04, PrinterError.Communication),
			(Error2Offset, 0x10, PrinterError.CoverOpen),
			(Error2Offset, 0x40, PrinterError.MediaCannotBeFed),
			(Error2Offset, 0x80, PrinterError.System)
		];

		#endregion

		#region Public Methods

		#region Parse

		/// <summary>
		/// Reads a status packet.
		/// </summary>
		/// <param name="packet">The bytes the printer sent; null when it did not answer.</param>
		/// <returns>The state, or null when the bytes are not a status packet.</returns>
		public static PrinterStatus? Parse(byte[]? packet)
		{
			// Fixed start of every packet: print head mark, size, series "B".
			if (packet is not { Length: PacketLength } || packet[0] != 0x80 || packet[1] != 0x20 || packet[2] != 0x42) return null;

			return new PrinterStatus(
				packet[MediaWidthOffset],
				packet[MediaLengthOffset],
				ReadMediaType(packet[MediaTypeOffset]),
				ReadErrors(packet),
				packet[PhaseOffset] == PhasePrinting);
		}

		#endregion

		#endregion

		#region Private Methods

		#region ReadErrors

		/// <summary>
		/// Lists the reported problems, each one once.
		/// </summary>
		private static List<PrinterError> ReadErrors(byte[] packet)
		{
			var errors = ErrorBits.Where(bit => (packet[bit.Offset] & bit.Mask) != 0).Select(bit => bit.Error).Distinct().ToList();

			// An error without a known reason must not look like a ready printer.
			if (errors.Count == 0 && packet[StatusTypeOffset] == StatusTypeError) errors.Add(PrinterError.Unknown);

			return errors;
		}

		#endregion

		#region ReadMediaType

		/// <summary>
		/// Reads the kind of roll; the codes differ between printer generations. Null without a roll or for an unknown code.
		/// </summary>
		private static MediaType? ReadMediaType(byte code) => code switch
		{
			0x0A or 0x4A => MediaType.Endless,
			0x0B or 0x4B => MediaType.DieCut,
			_ => null
		};

		#endregion

		#endregion
	}
}
