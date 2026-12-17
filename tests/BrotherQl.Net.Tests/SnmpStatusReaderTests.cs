using System.Diagnostics;
using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for reading the status over SNMP (SnmpStatusReader), against a UDP socket on this computer.
	/// </summary>
	public sealed class SnmpStatusReaderTests : IDisposable
	{
		#region Constants + Static Fields

		private const string Localhost = "127.0.0.1";

		/// <summary>
		/// Status packet of the real printer: 38 mm endless tape, ready.
		/// </summary>
		private static readonly byte[] Packet = Convert.FromHexString("8020423444300000" + "0000260A00001300" + "0000000000000000" + "0000000000000000");

		private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(300);

		#endregion

		#region Private Properties

		private int Port => ((IPEndPoint)_printer.Client.LocalEndPoint!).Port;

		#endregion

		#region Private Fields

		private readonly UdpClient _printer = new(new IPEndPoint(IPAddress.Loopback, 0));

		#endregion

		#region Constructors + Dispose

		/// <inheritdoc />
		public void Dispose() => _printer.Dispose();

		#endregion

		#region Public Methods

		#region BuildRequest_HasTheExactBytes

		/// <summary>
		/// Compares the request byte by byte with an SNMP v1 GetRequest worked out by hand.
		/// </summary>
		[Fact]
		public void BuildRequest_HasTheExactBytes()
		{
			Assert.Equal(
				"302C" + "020100" + "04067075626C6963" + "A01F" + "020101" + "020100" + "020100" + "3014" + "3012" + "060E2B060104019303030309010601" + "00" + "0500",
				Convert.ToHexString(SnmpStatusReader.BuildRequest(1)));
		}

		#endregion

		#region ReadAsync_Answer_ReturnsThePacket

		/// <summary>
		/// Ensures the value of a correct answer is returned.
		/// </summary>
		[Fact]
		public async Task ReadAsync_Answer_ReturnsThePacket()
		{
			var reading = CreateReader().ReadAsync(Localhost, CancellationToken.None);
			await AnswerAsync(_printer, id => BuildResponse(id));

			Assert.Equal(Packet, await reading);
		}

		#endregion

		#region ReadAsync_Cancelled_Throws

		/// <summary>
		/// Ensures the caller can cancel before and while waiting.
		/// </summary>
		[Fact]
		public async Task ReadAsync_Cancelled_Throws()
		{
			using var cancellation = new CancellationTokenSource();
			var reading = new SnmpStatusReader(Port, TimeSpan.FromSeconds(30)).ReadAsync(Localhost, cancellation.Token);
			await _printer.ReceiveAsync();
			await cancellation.CancelAsync();

			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateReader().ReadAsync(Localhost, cancellation.Token));
		}

		#endregion

		#region ReadAsync_LostRequest_IsRepeated

		/// <summary>
		/// Ensures a request without an answer is sent a second time with the same id.
		/// </summary>
		[Fact]
		public async Task ReadAsync_LostRequest_IsRepeated()
		{
			var reading = new SnmpStatusReader(Port, TimeSpan.FromSeconds(1)).ReadAsync(Localhost, CancellationToken.None);
			var first = await _printer.ReceiveAsync();
			var second = await _printer.ReceiveAsync();
			await _printer.SendAsync(BuildResponse(ReadRequestId(second.Buffer)), second.RemoteEndPoint);

			Assert.Equal(first.Buffer, second.Buffer);
			Assert.Equal(Packet, await reading);
		}

		#endregion

		#region ReadAsync_NoListener_ReturnsNull

		/// <summary>
		/// Ensures a closed port or an unreadable address is the same as no answer.
		/// </summary>
		[Fact]
		public async Task ReadAsync_NoListener_ReturnsNull()
		{
			var reader = CreateReader();
			_printer.Dispose();

			Assert.Null(await reader.ReadAsync(Localhost, CancellationToken.None));
			Assert.Null(await reader.ReadAsync("no address", CancellationToken.None));
		}

		#endregion

		#region ReadAsync_OtherSender_IsIgnored

		/// <summary>
		/// Ensures a correct answer from another port does not count.
		/// </summary>
		[Fact]
		public async Task ReadAsync_OtherSender_IsIgnored()
		{
			using var stranger = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
			var reading = CreateReader().ReadAsync(Localhost, CancellationToken.None);
			var request = await _printer.ReceiveAsync();
			await stranger.SendAsync(BuildResponse(ReadRequestId(request.Buffer)), request.RemoteEndPoint);

			Assert.Null(await reading);
		}

		#endregion

		#region ReadAsync_Timeout_ReturnsNull

		/// <summary>
		/// Ensures a silent printer is asked exactly twice and ends without an exception.
		/// </summary>
		[Fact]
		public async Task ReadAsync_Timeout_ReturnsNull()
		{
			var stopwatch = Stopwatch.StartNew();

			Assert.Null(await CreateReader().ReadAsync(Localhost, CancellationToken.None));
			Assert.InRange(stopwatch.ElapsedMilliseconds, 500, 10_000);

			await _printer.ReceiveAsync();
			await _printer.ReceiveAsync();
			Assert.Equal(0, _printer.Available);
		}

		#endregion

		#region ReadAsync_UnusableAnswer_ReturnsNull

		/// <summary>
		/// Ensures an SNMP error, another object, another type of value and garbage give no packet, without waiting for the timeout.
		/// </summary>
		[Theory]
		[InlineData("error")]
		[InlineData("oid")]
		[InlineData("type")]
		[InlineData("version")]
		[InlineData("truncated")]
		[InlineData("garbage")]
		[InlineData("empty")]
		public async Task ReadAsync_UnusableAnswer_ReturnsNull(string kind)
		{
			var reading = new SnmpStatusReader(Port, TimeSpan.FromSeconds(30)).ReadAsync(Localhost, CancellationToken.None);
			await AnswerAsync(_printer, id => kind switch
			{
				"error" => BuildResponse(id, errorStatus: 2),
				"oid" => BuildResponse(id, oid: "1.3.6.1.2.1.1.1.0"),
				"type" => BuildResponse(id, isText: false),
				"version" => BuildResponse(id, version: 1),
				"truncated" => BuildResponse(id)[..40],
				"garbage" => [1, 2, 3, 4, 5],
				_ => []
			});

			Assert.Null(await reading.WaitAsync(TimeSpan.FromSeconds(10)));
		}

		#endregion

		#region ReadAsync_WrongRequestId_IsSkipped

		/// <summary>
		/// Ensures an answer to another request is skipped and the right one after it is still taken.
		/// </summary>
		[Fact]
		public async Task ReadAsync_WrongRequestId_IsSkipped()
		{
			var reading = CreateReader().ReadAsync(Localhost, CancellationToken.None);
			var request = await _printer.ReceiveAsync();
			var requestId = ReadRequestId(request.Buffer);
			await _printer.SendAsync(BuildResponse(requestId - 1, value: new byte[32]), request.RemoteEndPoint);
			await _printer.SendAsync(BuildResponse(requestId), request.RemoteEndPoint);

			Assert.Equal(Packet, await reading);
		}

		#endregion

		#region ReadAsync_WrongRequestIdOnly_ReturnsNull

		/// <summary>
		/// Ensures an answer to another request alone is no answer.
		/// </summary>
		[Fact]
		public async Task ReadAsync_WrongRequestIdOnly_ReturnsNull()
		{
			var reading = CreateReader().ReadAsync(Localhost, CancellationToken.None);
			await AnswerAsync(_printer, id => BuildResponse(id - 1));

			Assert.Null(await reading);
		}

		#endregion

		#endregion

		#region Internal Methods

		#region AnswerAsync

		/// <summary>
		/// Waits for a request and answers it.
		/// </summary>
		internal static async Task AnswerAsync(UdpClient printer, Func<int, byte[]> createResponse)
		{
			var request = await printer.ReceiveAsync();
			await printer.SendAsync(createResponse(ReadRequestId(request.Buffer)), request.RemoteEndPoint);
		}

		#endregion

		#region BuildResponse

		/// <summary>
		/// Builds an SNMP answer, correct unless told otherwise.
		/// </summary>
		internal static byte[] BuildResponse(int requestId, int errorStatus = 0, string oid = SnmpStatusReader.StatusOid, bool isText = true, int version = 0, byte[]? value = null)
		{
			var writer = new AsnWriter(AsnEncodingRules.BER);
			using (writer.PushSequence())
			{
				writer.WriteInteger(version);
				writer.WriteOctetString("public"u8);
				using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2)))
				{
					writer.WriteInteger(requestId);
					writer.WriteInteger(errorStatus);
					writer.WriteInteger(0);
					using (writer.PushSequence())
					using (writer.PushSequence())
					{
						writer.WriteObjectIdentifier(oid);
						if (isText) writer.WriteOctetString(value ?? Packet);
						else writer.WriteInteger(5);
					}
				}
			}

			return writer.Encode();
		}

		#endregion

		#endregion

		#region Private Methods

		#region CreateReader

		/// <summary>
		/// Creates a reader for the local socket with a short timeout.
		/// </summary>
		private SnmpStatusReader CreateReader() => new(Port, ShortTimeout);

		#endregion

		#region ReadRequestId

		/// <summary>
		/// Reads the id of a request.
		/// </summary>
		private static int ReadRequestId(byte[] request)
		{
			var message = new AsnReader(request, AsnEncodingRules.BER).ReadSequence();
			message.ReadInteger();
			message.ReadOctetString();
			return (int)message.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadInteger();
		}

		#endregion

		#endregion
	}
}
