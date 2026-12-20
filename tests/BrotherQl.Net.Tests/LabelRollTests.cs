using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for the roll table (LabelRoll).
	/// </summary>
	public class LabelRollTests
	{
		#region Public Methods

		#region Find

		/// <summary>
		/// Ensures only supported rolls are found.
		/// </summary>
		[Theory]
		[InlineData(MediaType.Endless, 12, 106)]
		[InlineData(MediaType.Endless, 29, 306)]
		[InlineData(MediaType.Endless, 38, 413)]
		[InlineData(MediaType.Endless, 62, null)]
		[InlineData(MediaType.DieCut, 29, null)]
		[InlineData(null, 0, null)]
		public void Find(MediaType? type, int widthMm, int? printablePins)
		{
			Assert.Equal(printablePins, LabelRoll.Find(type, widthMm)?.PrintablePins);
			Assert.Equal(printablePins, LabelRoll.Find(new PrinterStatus(widthMm, 0, type, [], false))?.PrintablePins);
			Assert.Null(LabelRoll.Find(null));
		}

		#endregion

		#region GetCutLengthMm

		/// <summary>
		/// Ensures the blank margins are part of the length.
		/// </summary>
		[Fact]
		public void GetCutLengthMm()
		{
			Assert.Equal(91.4, LabelRoll.GetCutLengthMm(1010));
		}

		#endregion

		#region Supported_PinsAddUp

		/// <summary>
		/// Ensures every row of the table covers exactly the print head.
		/// </summary>
		[Fact]
		public void Supported_PinsAddUp()
		{
			Assert.All(LabelRoll.Supported, roll => Assert.Equal(RasterEncoder.HeadPins, roll.LeftMarginPins + roll.PrintablePins + roll.RightMarginPins));
		}

		#endregion

		#endregion
	}
}
