namespace BrotherQl
{
	/// <summary>
	/// The printer cannot be reached or stopped taking data.
	/// </summary>
	/// <param name="message">Description of the problem.</param>
	/// <param name="address">The printer.</param>
	/// <param name="isJobInterrupted">Whether the job had already started.</param>
	/// <param name="innerException">The cause.</param>
	public sealed class PrinterUnreachableException(string message, PrinterAddress address, bool isJobInterrupted, Exception? innerException = null) : Exception(message, innerException)
	{
		/// <summary>
		/// The printer.
		/// </summary>
		public PrinterAddress Address { get; } = address;

		/// <summary>
		/// True when the connection broke off during a job: some of the labels may have been printed. False when nothing was sent.
		/// </summary>
		public bool IsJobInterrupted { get; } = isJobInterrupted;
	}
}
