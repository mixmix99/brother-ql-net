namespace BrotherQl
{
	/// <summary>
	/// State of a label printer as it reports it.
	/// </summary>
	/// <param name="MediaWidthMm">Width of the loaded roll in millimetres, 0 without a roll.</param>
	/// <param name="MediaLengthMm">Length of one label in millimetres, 0 for endless tape.</param>
	/// <param name="MediaType">Kind of the loaded roll, null without a roll.</param>
	/// <param name="Errors">Problems the printer reports, empty when there are none.</param>
	/// <param name="IsPrinting">Whether the printer says that it is printing. A QL-1110NWB did not say so over the network in tests.</param>
	public sealed record PrinterStatus(int MediaWidthMm, int MediaLengthMm, MediaType? MediaType, IReadOnlyList<PrinterError> Errors, bool IsPrinting);
}
