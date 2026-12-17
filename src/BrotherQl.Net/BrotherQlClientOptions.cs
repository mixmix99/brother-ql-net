namespace BrotherQl
{
	/// <summary>
	/// Timeouts of a <see cref="BrotherQlClient"/>.
	/// </summary>
	public sealed record BrotherQlClientOptions
	{
		/// <summary>
		/// How long connecting for a print job may take.
		/// </summary>
		public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

		/// <summary>
		/// How long the printer may take no data during a job. Generous, because it stops reading while its buffer is full and it prints.
		/// </summary>
		public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

		/// <summary>
		/// How long to wait for the state. An unanswered request is sent once more, so a printer that is off takes twice as long.
		/// </summary>
		public TimeSpan StatusTimeout { get; init; } = TimeSpan.FromSeconds(2);
	}
}
