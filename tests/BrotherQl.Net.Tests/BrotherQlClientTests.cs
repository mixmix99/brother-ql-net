using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for sending jobs to Brother printers (BrotherQlClient), against a TCP listener on this computer.
	/// </summary>
	public sealed class BrotherQlClientTests : IDisposable
	{
		#region Constants + Static Fields

		private static readonly LabelRoll Roll = LabelRoll.Supported[1];

		/// <summary>
		/// Ends a test that hangs.
		/// </summary>
		private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

		#endregion

		#region Private Properties

		private PrinterAddress Address => new("127.0.0.1", ((IPEndPoint)_printer.LocalEndpoint).Port);

		#endregion

		#region Private Fields

		private readonly TcpListener _printer = new(IPAddress.Loopback, 0);

		#endregion

		#region Constructors + Dispose

		/// <summary>
		/// Starts the listener. Its small receive buffer makes it block the sender early, like a printer.
		/// </summary>
		public BrotherQlClientTests()
		{
			_printer.Server.ReceiveBufferSize = 8 * 1024;
			_printer.Start();
		}

		/// <inheritdoc />
		public void Dispose() => _printer.Dispose();

		#endregion

		#region Public Methods

		#region Client_CanBeRegisteredAsSingleton

		/// <summary>
		/// Ensures the optional constructor parameters do not get in the way of dependency injection.
		/// </summary>
		[Fact]
		public void Client_CanBeRegisteredAsSingleton()
		{
			using var services = new ServiceCollection().AddLogging().AddSingleton<IBrotherQlClient, BrotherQlClient>().BuildServiceProvider();

			Assert.IsType<BrotherQlClient>(services.GetRequiredService<IBrotherQlClient>());
		}

		#endregion

		#region GetStatusAsync_Answer_IsParsed

		/// <summary>
		/// Ensures the packet that is read over SNMP is turned into the state.
		/// </summary>
		[Fact]
		public async Task GetStatusAsync_Answer_IsParsed()
		{
			using var printer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
			var reading = CreateStatusClient(printer, TimeSpan.FromSeconds(10)).GetStatusAsync(Address, CancellationToken.None);
			await SnmpStatusReaderTests.AnswerAsync(printer, id => SnmpStatusReaderTests.BuildResponse(id));

			Assert.Equal(38, (await reading)?.MediaWidthMm);
		}

		#endregion

		#region GetStatusAsync_NoAnswer_ReturnsNull

		/// <summary>
		/// Ensures the state is null without an answer.
		/// </summary>
		[Fact]
		public async Task GetStatusAsync_NoAnswer_ReturnsNull()
		{
			using var printer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

			Assert.Null(await CreateStatusClient(printer, TimeSpan.FromMilliseconds(100)).GetStatusAsync(Address, CancellationToken.None));
		}

		#endregion

		#region PrintAsync_CancelledAfterStart_SendsTheWholeJob

		/// <summary>
		/// Ensures a job that has started arrives completely although the caller cancels.
		/// </summary>
		[Fact]
		public async Task PrintAsync_CancelledAfterStart_SendsTheWholeJob()
		{
			using var cancellation = new CancellationTokenSource();
			var label = CreateNoise(1);
			var printing = CreateClient().PrintAsync(Address, label, Roll, 50, cancellation.Token);

			using var connection = await AcceptAsync();
			var start = new byte[1];
			await connection.GetStream().ReadExactlyAsync(start);
			await cancellation.CancelAsync();
			await Task.Delay(100);
			Assert.False(printing.IsCompleted);

			byte[] received = [.. start, .. await ReadToEndAsync(connection)];
			connection.Close();
			await printing.WaitAsync(TestTimeout);

			Assert.Equal(RasterEncoder.Encode(label, Roll, 50), received);
		}

		#endregion

		#region PrintAsync_CancelledBeforeStart_SendsNothing

		/// <summary>
		/// Ensures a cancelled call does not connect at all.
		/// </summary>
		[Fact]
		public async Task PrintAsync_CancelledBeforeStart_SendsNothing()
		{
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateClient().PrintAsync(Address, CreateNoise(1), Roll, 1, new CancellationToken(true)));

			Assert.False(_printer.Pending());
		}

		#endregion

		#region PrintAsync_ConnectionBreaks_Throws

		/// <summary>
		/// Ensures a connection that breaks during the job is an error and the next job can still be printed.
		/// </summary>
		[Fact]
		public async Task PrintAsync_ConnectionBreaks_Throws()
		{
			var client = CreateClient();
			var printing = client.PrintAsync(Address, CreateNoise(1), Roll, 50, CancellationToken.None);
			using (var connection = await AcceptAsync())
			{
				await connection.GetStream().ReadExactlyAsync(new byte[1]);
				connection.LingerState = new LingerOption(true, 0); // closes with a reset
			}

			var exception = await Assert.ThrowsAsync<PrinterUnreachableException>(() => printing.WaitAsync(TestTimeout));
			Assert.True(exception.IsJobInterrupted);
			Assert.Equal(Address, exception.Address);

			var label = CreateNoise(2);
			var next = client.PrintAsync(Address, label, Roll, 1, CancellationToken.None);
			using var nextConnection = await AcceptAsync();
			var received = await ReadToEndAsync(nextConnection);
			nextConnection.Close();
			await next.WaitAsync(TestTimeout);
			Assert.Equal(RasterEncoder.Encode(label, Roll, 1), received);
		}

		#endregion

		#region PrintAsync_NotReachable_Throws

		/// <summary>
		/// Ensures a closed port and an unreadable address are reported as not reachable.
		/// </summary>
		[Fact]
		public async Task PrintAsync_NotReachable_Throws()
		{
			var address = Address;
			_printer.Stop();

			var closed = await Assert.ThrowsAsync<PrinterUnreachableException>(() => CreateClient().PrintAsync(address, CreateNoise(1), Roll, 1, CancellationToken.None));
			var invalid = await Assert.ThrowsAsync<PrinterUnreachableException>(() => CreateClient().PrintAsync(address with { IpAddress = "printer" }, CreateNoise(1), Roll, 1, CancellationToken.None));

			Assert.Contains("127.0.0.1", closed.Message);
			Assert.False(closed.IsJobInterrupted);
			Assert.False(invalid.IsJobInterrupted);
		}

		#endregion

		#region PrintAsync_PrinterKeepsConnectionOpen_StillFinishes

		/// <summary>
		/// Ensures the job counts as sent when the printer never answers and never closes the connection.
		/// </summary>
		[Fact]
		public async Task PrintAsync_PrinterKeepsConnectionOpen_StillFinishes()
		{
			var label = CreateNoise(1);
			var printing = CreateClient().PrintAsync(Address, label, Roll, 1, CancellationToken.None);
			using var connection = await AcceptAsync();
			var received = await ReadToEndAsync(connection);

			await printing.WaitAsync(TestTimeout);
			Assert.Equal(RasterEncoder.Encode(label, Roll, 1), received);
		}

		#endregion

		#region PrintAsync_PrinterSendsData_LosesNothing

		/// <summary>
		/// Ensures unexpected messages of the printer do not reset the connection and cut off the end of the job.
		/// </summary>
		[Fact]
		public async Task PrintAsync_PrinterSendsData_LosesNothing()
		{
			var label = CreateNoise(1);
			var printing = CreateClient().PrintAsync(Address, label, Roll, 5, CancellationToken.None);
			using var connection = await AcceptAsync();
			await connection.GetStream().WriteAsync(new byte[32]);
			var received = await ReadToEndAsync(connection);
			connection.Close();

			await printing.WaitAsync(TestTimeout);
			Assert.Equal(RasterEncoder.Encode(label, Roll, 5), received);
		}

		#endregion

		#region PrintAsync_PrinterStopsReading_Throws

		/// <summary>
		/// Ensures a printer that takes no data any more ends the job after the idle timeout.
		/// </summary>
		[Fact]
		public async Task PrintAsync_PrinterStopsReading_Throws()
		{
			var printing = CreateClient(TimeSpan.FromMilliseconds(300)).PrintAsync(Address, CreateNoise(1), Roll, 50, CancellationToken.None);
			using var connection = await AcceptAsync();

			await Assert.ThrowsAsync<PrinterUnreachableException>(() => printing.WaitAsync(TestTimeout));
		}

		#endregion

		#region PrintAsync_SlowPrinter_IsNotAnError

		/// <summary>
		/// Ensures the idle timeout starts again whenever the printer takes data, so a job may take longer than the timeout.
		/// </summary>
		[Fact]
		public async Task PrintAsync_SlowPrinter_IsNotAnError()
		{
			var label = CreateNoise(1);
			var job = RasterEncoder.Encode(label, Roll, 50);
			var printing = CreateClient(TimeSpan.FromSeconds(1)).PrintAsync(Address, label, Roll, 50, CancellationToken.None);
			using var connection = await AcceptAsync();

			var received = new byte[job.Length];
			var pieceLength = job.Length / 15 + 1;
			for (var position = 0; position < job.Length; position += pieceLength)
			{
				await Task.Delay(150);
				await connection.GetStream().ReadExactlyAsync(received.AsMemory(position, Math.Min(pieceLength, job.Length - position)));
			}

			connection.Close();
			await printing.WaitAsync(TestTimeout);
			Assert.Equal(job, received);
		}

		#endregion

		#region PrintAsync_TwoJobs_RunOneAfterTheOther

		/// <summary>
		/// Ensures the second job only connects when the first one is finished, and both arrive complete.
		/// </summary>
		[Fact]
		public async Task PrintAsync_TwoJobs_RunOneAfterTheOther()
		{
			var client = CreateClient();
			MonochromeImage[] labels = [CreateNoise(1), CreateNoise(2)];
			var first = client.PrintAsync(Address, labels[0], Roll, 20, CancellationToken.None);
			using var firstConnection = await AcceptAsync();
			var second = client.PrintAsync(Address, labels[1], Roll, 20, CancellationToken.None);

			await Task.Delay(300);
			Assert.False(_printer.Pending());
			var firstJob = await ReadToEndAsync(firstConnection);
			Assert.False(_printer.Pending());
			firstConnection.Close();

			using var secondConnection = await AcceptAsync();
			var secondJob = await ReadToEndAsync(secondConnection);
			secondConnection.Close();
			await Task.WhenAll(first, second).WaitAsync(TestTimeout);

			Assert.Equal(RasterEncoder.Encode(labels[0], Roll, 20), firstJob);
			Assert.Equal(RasterEncoder.Encode(labels[1], Roll, 20), secondJob);
		}

		#endregion

		#region PrintAsync_Waiting_CanBeCancelled

		/// <summary>
		/// Ensures a job that waits for another one can be cancelled without disturbing it.
		/// </summary>
		[Fact]
		public async Task PrintAsync_Waiting_CanBeCancelled()
		{
			var client = CreateClient();
			var label = CreateNoise(1);
			var first = client.PrintAsync(Address, label, Roll, 20, CancellationToken.None);
			using var connection = await AcceptAsync();

			using var cancellation = new CancellationTokenSource();
			var second = client.PrintAsync(Address, CreateNoise(2), Roll, 1, cancellation.Token);
			await cancellation.CancelAsync();
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TestTimeout));

			var received = await ReadToEndAsync(connection);
			connection.Close();
			await first.WaitAsync(TestTimeout);

			Assert.Equal(RasterEncoder.Encode(label, Roll, 20), received);
			Assert.False(_printer.Pending());
		}

		#endregion

		#endregion

		#region Private Methods

		#region AcceptAsync

		/// <summary>
		/// Waits for the next connection.
		/// </summary>
		private Task<TcpClient> AcceptAsync() => _printer.AcceptTcpClientAsync().WaitAsync(TestTimeout);

		#endregion

		#region CreateClient

		/// <summary>
		/// Creates a client for print jobs.
		/// </summary>
		private static BrotherQlClient CreateClient(TimeSpan? idleTimeout = null) =>
			new(options: new BrotherQlClientOptions { IdleTimeout = idleTimeout ?? TimeSpan.FromSeconds(20) });

		#endregion

		#region CreateNoise

		/// <summary>
		/// Creates a label with random dots, which cannot be compressed and makes the job large.
		/// </summary>
		private static MonochromeImage CreateNoise(int seed)
		{
			var random = new Random(seed);
			return new MonochromeImage(1000, Roll.PrintablePins, [.. Enumerable.Range(0, 1000 * Roll.PrintablePins).Select(_ => random.Next(2) == 1)]);
		}

		#endregion

		#region CreateStatusClient

		/// <summary>
		/// Creates a client that asks a local UDP socket for the state.
		/// </summary>
		private static BrotherQlClient CreateStatusClient(UdpClient printer, TimeSpan timeout) =>
			new(null, new BrotherQlClientOptions { StatusTimeout = timeout }, ((IPEndPoint)printer.Client.LocalEndPoint!).Port);

		#endregion

		#region ReadToEndAsync

		/// <summary>
		/// Reads until the sender ends the job.
		/// </summary>
		private static async Task<byte[]> ReadToEndAsync(TcpClient connection)
		{
			using var received = new MemoryStream();
			await connection.GetStream().CopyToAsync(received).WaitAsync(TestTimeout);

			return received.ToArray();
		}

		#endregion

		#endregion
	}
}
