using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for creating images (MonochromeImage).
	/// </summary>
	public class MonochromeImageTests
	{
		#region Public Methods

		#region FromGrayscale_SplitsAtTheThreshold

		/// <summary>
		/// Ensures only pixels darker than the threshold are black and the rows keep their order.
		/// </summary>
		[Fact]
		public void FromGrayscale_SplitsAtTheThreshold()
		{
			byte[] pixels = [0, 127, 128, 255, 200, 10];

			var image = MonochromeImage.FromGrayscale(3, 2, pixels);

			Assert.Equal([true, true, false, false, false, true], image.Black);
			Assert.True(image[2, 1]);
			Assert.Equal([true, true, true, false, false, true], MonochromeImage.FromGrayscale(3, 2, pixels, threshold: 200).Black);
		}

		#endregion

		#region FromGrayscale_WrongSize_Throws

		/// <summary>
		/// Ensures sizes that do not match the pixels are refused, also when the product would overflow.
		/// </summary>
		[Theory]
		[InlineData(0, 4)]
		[InlineData(4, -1)]
		[InlineData(3, 2)]
		[InlineData(65536, 65536)]
		public void FromGrayscale_WrongSize_Throws(int width, int height)
		{
			Assert.ThrowsAny<ArgumentException>(() => MonochromeImage.FromGrayscale(width, height, new byte[4]));
		}

		#endregion

		#endregion
	}
}
