namespace BrotherQl
{
	/// <summary>
	/// A black and white image, as it is read (text runs from left to right).
	/// </summary>
	/// <param name="Width">Width in dots.</param>
	/// <param name="Height">Height in dots.</param>
	/// <param name="Black">One value per dot, row by row from the top left; true prints black.</param>
	public sealed record MonochromeImage(int Width, int Height, bool[] Black)
	{
		#region Public Properties

		/// <summary>
		/// Whether the dot is black.
		/// </summary>
		/// <param name="x">Column from the left.</param>
		/// <param name="y">Row from the top.</param>
		public bool this[int x, int y] => Black[y * Width + x];

		#endregion

		#region Public Methods

		#region FromGrayscale

		/// <summary>
		/// Creates an image from 8-bit grayscale pixels, which every image library can export.
		/// </summary>
		/// <param name="width">Width in pixels; one pixel becomes one dot.</param>
		/// <param name="height">Height in pixels.</param>
		/// <param name="pixels">One byte per pixel, row by row from the top left without padding; 0 is black, 255 is white.</param>
		/// <param name="threshold">Pixels darker than this value print black.</param>
		/// <exception cref="ArgumentException">The number of pixels does not match the size.</exception>
		public static MonochromeImage FromGrayscale(int width, int height, ReadOnlySpan<byte> pixels, byte threshold = 128)
		{
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
			if (pixels.Length != (long)width * height) throw new ArgumentException($"{width} x {height} pixels need {(long)width * height} bytes, not {pixels.Length}.", nameof(pixels));

			var black = new bool[pixels.Length];
			for (var index = 0; index < black.Length; index++) black[index] = pixels[index] < threshold;

			return new MonochromeImage(width, height, black);
		}

		#endregion

		#endregion
	}
}
