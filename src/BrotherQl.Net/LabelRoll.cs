namespace BrotherQl
{
	/// <summary>
	/// A label roll, with the facts needed to draw a label and to place it on the print head.
	/// </summary>
	/// <param name="Type">Endless tape or die-cut labels.</param>
	/// <param name="WidthMm">Width of the roll as the printer reports it.</param>
	/// <param name="LeftMarginPins">Unused pins on the left of the print area, seen in the direction the paper runs.</param>
	/// <param name="PrintablePins">Pins of the print area, the height of the label image.</param>
	/// <param name="RightMarginPins">Unused pins on the right of the print area.</param>
	public sealed record LabelRoll(MediaType Type, int WidthMm, int LeftMarginPins, int PrintablePins, int RightMarginPins)
	{
		#region Constants + Static Fields

		/// <summary>
		/// Resolution of the print head and along the tape in dots per inch.
		/// </summary>
		public const int Dpi = 300;

		/// <summary>
		/// Blank tape before and after the print area of endless tape in dots (3 mm, the smallest the printer allows).
		/// </summary>
		public const int FeedMarginDots = 35;

		#endregion

		#region Public Properties

		/// <summary>
		/// All supported rolls. To support another endless roll, add its row from the table "Print area" in Brother's
		/// "Raster Command Reference QL-1100/1110NWB/1115NWB". Die-cut rolls also need a fixed label length and no feed margin,
		/// which <see cref="RasterEncoder"/> does not know yet.
		/// </summary>
		public static IReadOnlyList<LabelRoll> Supported { get; } =
		[
			new(MediaType.Endless, WidthMm: 12, LeftMarginPins: 1116, PrintablePins: 106, RightMarginPins: 74),
			new(MediaType.Endless, WidthMm: 29, LeftMarginPins: 940, PrintablePins: 306, RightMarginPins: 50),
			new(MediaType.Endless, WidthMm: 38, LeftMarginPins: 827, PrintablePins: 413, RightMarginPins: 56)
		];

		#endregion

		#region Public Methods

		#region Find

		/// <summary>
		/// Finds the supported roll the printer reports, or null when none is loaded or it is not supported.
		/// </summary>
		/// <param name="status">State of the printer; null when it did not answer.</param>
		public static LabelRoll? Find(PrinterStatus? status) => status == null ? null : Find(status.MediaType, status.MediaWidthMm);

		/// <summary>
		/// Finds a supported roll, or null when there is none.
		/// </summary>
		/// <param name="type">Kind of the roll.</param>
		/// <param name="widthMm">Width of the roll in millimetres.</param>
		public static LabelRoll? Find(MediaType? type, int widthMm) => Supported.FirstOrDefault(roll => roll.Type == type && roll.WidthMm == widthMm);

		#endregion

		#region GetCutLengthMm

		/// <summary>
		/// Length of the cut label in millimetres for a print area of the given length, blank margins included.
		/// </summary>
		/// <param name="printLengthDots">Width of the label image in dots.</param>
		public static double GetCutLengthMm(int printLengthDots) => Math.Round((printLengthDots + 2 * FeedMarginDots) * 25.4 / Dpi, 1);

		#endregion

		#endregion
	}
}
