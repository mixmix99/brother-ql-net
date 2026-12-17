using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrotherQl
{
	/// <summary>
	/// Prints on Brother QL-1100 series printers: jobs go to the raw TCP port, the state is read over SNMP.
	/// Use one instance for the whole application, as it keeps the jobs of one printer apart. It is safe for use by several threads.
	/// </summary>
	public sealed class BrotherQlClient : IBrotherQlClient
	{
		#region Constants + Static Fields

		/// <summary>
		/// Size of the pieces a job is sent in and of the send buffer. The buffer is small on purpose: the system would otherwise
		/// take the whole job at once, and neither a printer that stopped reading nor the real end of the transfer would be noticed.
		/// </summary>
		private const int SendBufferBytes = 16 * 1024;

		/// <summary>
		/// How long to wait for the printer to close the connection after the last byte.
		/// </summary>
		private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

		#endregion

		#region Private Fields

		private readonly ILogger _logger;

		private readonly BrotherQlClientOptions _options;

		/// <summary>
		/// One lock per printer. They are kept, there are only a few printers.
		/// </summary>
		private readonly ConcurrentDictionary<IPAddress, SemaphoreSlim> _printerLocks = new();

		private readonly SnmpStatusReader _statusReader;

		#endregion

		#region Constructors + Dispose

		/// <summary>
		/// Creates the client.
		/// </summary>
		/// <param name="logger">Logs the jobs; nothing is logged when left out.</param>
		/// <param name="options">Timeouts; the defaults fit a printer in the local network.</param>
		public BrotherQlClient(ILogger<BrotherQlClient>? logger = null, BrotherQlClientOptions? options = null)
			: this(logger, options, SnmpStatusReader.DefaultPort)
		{
		}

		/// <summary>
		/// Creates a client that asks another UDP port for the state, for tests.
		/// </summary>
		internal BrotherQlClient(ILogger<BrotherQlClient>? logger, BrotherQlClientOptions? options, int statusPort)
		{
			_logger = logger ?? NullLogger<BrotherQlClient>.Instance;
			_options = options ?? new BrotherQlClientOptions();
			_statusReader = new SnmpStatusReader(statusPort, _options.StatusTimeout);
		}

		#endregion

		#region Public Methods

		#region GetStatusAsync

		/// <inheritdoc />
		public async Task<PrinterStatus?> GetStatusAsync(PrinterAddress address, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(address);
			return StatusParser.Parse(await _statusReader.ReadAsync(address.IpAddress, cancellationToken).ConfigureAwait(false));
		}

		#endregion

		#region PrintAsync

		/// <inheritdoc />
		public async Task PrintAsync(PrinterAddress address, MonochromeImage label, LabelRoll roll, int count = 1, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(address);
			var job = RasterEncoder.Encode(label, roll, count);
			if (!IPAddress.TryParse(address.IpAddress, out var ipAddress)) throw CreateNotReachableException(address, null);

			var printerLock = _printerLocks.GetOrAdd(ipAddress, _ => new SemaphoreSlim(1, 1));
			await printerLock.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				using var socket = new Socket(ipAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendBufferSize = SendBufferBytes };
				await ConnectAsync(socket, new IPEndPoint(ipAddress, address.Port), address, cancellationToken).ConfigureAwait(false);

				// Last chance to cancel: a job that stops halfway would leave the printer waiting for the rest.
				cancellationToken.ThrowIfCancellationRequested();

				_logger.LogInformation("Sending {Count} label(s) ({Bytes} bytes) to label printer {IpAddress}:{Port}", count, job.Length, address.IpAddress, address.Port);
				var stopwatch = Stopwatch.StartNew();
				await SendAsync(socket, job, address).ConfigureAwait(false);
				await CloseAsync(socket, address).ConfigureAwait(false);
				_logger.LogInformation("Sent {Count} label(s) to label printer {IpAddress}:{Port} in {ElapsedMs} ms", count, address.IpAddress, address.Port, stopwatch.ElapsedMilliseconds);
			}
			finally
			{
				printerLock.Release();
			}
		}

		#endregion

		#endregion

		#region Private Methods

		#region CloseAsync

		/// <summary>
		/// Ends the connection so that the last bytes still arrive. The printer does not confirm a job, so nothing here decides
		/// whether it was successful.
		/// </summary>
		private async Task CloseAsync(Socket socket, PrinterAddress address)
		{
			using var timeout = new CancellationTokenSource(CloseTimeout);
			var buffer = new byte[256];

			try
			{
				socket.Shutdown(SocketShutdown.Send);

				// Reads away whatever comes: closing a socket with unread data resets the connection and would drop bytes on their way.
				while (await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false) > 0)
				{
				}
			}
			catch (OperationCanceledException)
			{
				// The printer keeps the connection open. The system still delivers the rest after the socket is closed.
			}
			catch (SocketException exception)
			{
				_logger.LogWarning(exception, "Label printer {IpAddress}:{Port} closed the connection abruptly after the job", address.IpAddress, address.Port);
			}
		}

		#endregion

		#region ConnectAsync

		/// <summary>
		/// Connects within the timeout.
		/// </summary>
		private async Task ConnectAsync(Socket socket, IPEndPoint endPoint, PrinterAddress address, CancellationToken cancellationToken)
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(_options.ConnectTimeout);

			try
			{
				await socket.ConnectAsync(endPoint, timeout.Token).ConfigureAwait(false);
			}
			catch (Exception exception) when (exception is SocketException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
			{
				_logger.LogWarning(exception, "Label printer {IpAddress}:{Port} cannot be reached", address.IpAddress, address.Port);
				throw CreateNotReachableException(address, exception);
			}
		}

		#endregion

		#region CreateNotReachableException

		/// <summary>
		/// Creates the exception for a printer that does not accept a connection.
		/// </summary>
		private static PrinterUnreachableException CreateNotReachableException(PrinterAddress address, Exception? innerException) =>
			new($"The label printer {address.IpAddress}:{address.Port} cannot be reached.", address, isJobInterrupted: false, innerException);

		#endregion

		#region SendAsync

		/// <summary>
		/// Sends the job. Only ends early when the connection breaks or the printer takes no data for too long.
		/// </summary>
		private async Task SendAsync(Socket socket, byte[] job, PrinterAddress address)
		{
			using var idle = new CancellationTokenSource();
			var sent = 0;

			try
			{
				while (sent < job.Length)
				{
					// Starts again with every piece the printer takes.
					idle.CancelAfter(_options.IdleTimeout);
					sent += await socket.SendAsync(job.AsMemory(sent, Math.Min(SendBufferBytes, job.Length - sent)), SocketFlags.None, idle.Token).ConfigureAwait(false);
				}
			}
			catch (Exception exception) when (exception is SocketException or OperationCanceledException)
			{
				_logger.LogError(exception, "Label printer {IpAddress}:{Port} stopped taking data after {Sent} of {Bytes} bytes", address.IpAddress, address.Port, sent, job.Length);
				throw new PrinterUnreachableException($"The connection to the label printer {address.IpAddress}:{address.Port} broke off during the job, possibly not all labels were printed.", address, isJobInterrupted: true, exception);
			}
		}

		#endregion

		#endregion
	}
}
