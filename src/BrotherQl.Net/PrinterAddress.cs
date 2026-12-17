namespace BrotherQl
{
	/// <summary>
	/// Address of a label printer.
	/// </summary>
	/// <param name="IpAddress">IP address of the printer; host names are not resolved.</param>
	/// <param name="Port">TCP port for raw print jobs.</param>
	public sealed record PrinterAddress(string IpAddress, int Port = PrinterAddress.DefaultPort)
	{
		/// <summary>
		/// Port the printers listen on for raw print jobs.
		/// </summary>
		public const int DefaultPort = 9100;
	}
}
