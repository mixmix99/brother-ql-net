namespace BrotherQl
{
	/// <summary>
	/// Talks to a Brother QL label printer in the local network: reads its state and sends print jobs.
	/// </summary>
	public interface IBrotherQlClient
	{
		/// <summary>
		/// Reads the state of the printer and the loaded roll.
		/// </summary>
		/// <param name="address">Where the printer is.</param>
		/// <param name="cancellationToken">Cancels the request.</param>
		/// <returns>The state, or null when the printer does not answer.</returns>
		Task<PrinterStatus?> GetStatusAsync(PrinterAddress address, CancellationToken cancellationToken = default);

		/// <summary>
		/// Prints the label as one job and cuts every copy. Returns when everything is sent, the printer may still be printing then;
		/// it never confirms a job. Jobs for the same printer run one after the other. Once sending has started it is not cancelled any
		/// more, because half a job would leave the printer waiting for the rest.
		/// </summary>
		/// <param name="address">Where the printer is.</param>
		/// <param name="label">The label as it is read; its height is <see cref="LabelRoll.PrintablePins"/> of the roll.</param>
		/// <param name="roll">The loaded roll, see <see cref="LabelRoll.Find(PrinterStatus)"/>.</param>
		/// <param name="count">Number of copies.</param>
		/// <param name="cancellationToken">Cancels waiting for an earlier job and connecting.</param>
		/// <exception cref="ArgumentException">The label does not fit the roll, or the roll or count cannot be printed.</exception>
		/// <exception cref="PrinterUnreachableException">The printer cannot be reached or stopped taking data.</exception>
		Task PrintAsync(PrinterAddress address, MonochromeImage label, LabelRoll roll, int count = 1, CancellationToken cancellationToken = default);
	}
}
