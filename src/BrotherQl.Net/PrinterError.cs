namespace BrotherQl
{
	/// <summary>
	/// Problem a label printer reports.
	/// </summary>
	public enum PrinterError
	{
		/// <summary>
		/// The printer reports an error without a known reason.
		/// </summary>
		Unknown = 0,

		/// <summary>
		/// No label roll is loaded.
		/// </summary>
		NoMedia = 1,

		/// <summary>
		/// The cutter is jammed.
		/// </summary>
		CutterJam = 2,

		/// <summary>
		/// The loaded roll is not the one the job was made for.
		/// </summary>
		WrongMedia = 3,

		/// <summary>
		/// The cover is open.
		/// </summary>
		CoverOpen = 4,

		/// <summary>
		/// The labels cannot be fed, also when the roll is used up.
		/// </summary>
		MediaCannotBeFed = 5,

		/// <summary>
		/// The connection to the printer was disturbed or its buffer is full.
		/// </summary>
		Communication = 6,

		/// <summary>
		/// The printer has an internal error.
		/// </summary>
		System = 7
	}
}
