using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;

namespace BrotherQl
{
	/// <summary>
	/// Reads the status packet of a Brother printer over SNMP. The port for print jobs never answers, so this is the only way to
	/// learn the loaded roll over the network.
	/// </summary>
	internal sealed class SnmpStatusReader
	{
		#region Constants + Static Fields

		/// <summary>
		/// UDP port of SNMP.
		/// </summary>
		public const int DefaultPort = 161;

		/// <summary>
		/// Object of Brother's private SNMP tree that holds the status packet.
		/// </summary>
		public const string StatusOid = "1.3.6.1.4.1.2435.3.3.9.1.6.1.0";

		/// <summary>
		/// First try and one retry, as UDP may lose a packet.
		/// </summary>
		private const int Attempts = 2;

		private const int SnmpVersion1 = 0;

		private static readonly byte[] Community = "public"u8.ToArray();

		private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

		private static readonly Asn1Tag GetRequestTag = new(TagClass.ContextSpecific, 0, isConstructed: true);

		private static readonly Asn1Tag GetResponseTag = new(TagClass.ContextSpecific, 2, isConstructed: true);

		#endregion

		#region Private Fields

		private readonly int _port;

		private readonly TimeSpan _timeout;

		#endregion

		#region Constructors + Dispose

		/// <summary>
		/// Creates the reader.
		/// </summary>
		/// <param name="port">UDP port of the printer; only tests use another one.</param>
		/// <param name="timeout">How long to wait for each answer, 2 seconds when left out.</param>
		public SnmpStatusReader(int port = DefaultPort, TimeSpan? timeout = null)
		{
			_port = port;
			_timeout = timeout ?? DefaultTimeout;
		}

		#endregion

		#region Public Methods

		#region BuildRequest

		/// <summary>
		/// Builds the SNMP v1 GetRequest for the status packet.
		/// </summary>
		/// <param name="requestId">Number the answer repeats.</param>
		public static byte[] BuildRequest(int requestId)
		{
			var writer = new AsnWriter(AsnEncodingRules.DER);
			using (writer.PushSequence())
			{
				writer.WriteInteger(SnmpVersion1);
				writer.WriteOctetString(Community);
				using (writer.PushSequence(GetRequestTag))
				{
					writer.WriteInteger(requestId);
					writer.WriteInteger(0); // error status
					writer.WriteInteger(0); // error index
					using (writer.PushSequence())
					using (writer.PushSequence())
					{
						writer.WriteObjectIdentifier(StatusOid);
						writer.WriteNull();
					}
				}
			}

			return writer.Encode();
		}

		#endregion

		#region ReadAsync

		/// <summary>
		/// Asks the printer for its status packet.
		/// </summary>
		/// <param name="ipAddress">IPv4 address of the printer.</param>
		/// <param name="cancellationToken">Cancels the request.</param>
		/// <returns>The raw bytes, or null when there is no usable answer.</returns>
		/// <exception cref="OperationCanceledException">The caller cancelled.</exception>
		public async Task<byte[]?> ReadAsync(string ipAddress, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!IPAddress.TryParse(ipAddress, out var address)) return null;

			// The retry uses the same id and socket, so a late answer to the first request still counts.
			var requestId = Random.Shared.Next(1, int.MaxValue);
			var request = BuildRequest(requestId);

			try
			{
				// A connected UDP socket only receives what comes from this address and port: the check of the sender.
				using var socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
				await socket.ConnectAsync(new IPEndPoint(address, _port), cancellationToken).ConfigureAwait(false);

				for (var attempt = 0; attempt < Attempts; attempt++)
				{
					var (isAnswered, value) = await TryRequestAsync(socket, request, requestId, cancellationToken).ConfigureAwait(false);
					if (isAnswered) return value;
				}
			}
			catch (SocketException)
			{
				// No route or no network: the same as a printer that is off.
			}

			return null;
		}

		#endregion

		#endregion

		#region Private Methods

		#region ParseResponse

		/// <summary>
		/// Reads an SNMP answer. The value is null when the printer reports an error or answers for another object.
		/// </summary>
		/// <exception cref="AsnContentException">The bytes are not an SNMP v1 answer.</exception>
		private static (int RequestId, byte[]? Value) ParseResponse(ReadOnlyMemory<byte> datagram)
		{
			// BER, not DER: SNMP agents may write lengths in a longer form than needed.
			var message = new AsnReader(datagram, AsnEncodingRules.BER).ReadSequence();
			if (ReadInt32(message) != SnmpVersion1) throw new AsnContentException("Not an SNMP v1 message.");
			message.ReadOctetString(); // community

			var response = message.ReadSequence(GetResponseTag);
			var requestId = ReadInt32(response);
			var errorStatus = ReadInt32(response);
			ReadInt32(response); // error index
			if (errorStatus != 0) return (requestId, null);

			var variable = response.ReadSequence().ReadSequence();
			return variable.ReadObjectIdentifier() == StatusOid ? (requestId, variable.ReadOctetString()) : (requestId, null);
		}

		#endregion

		#region ReadInt32

		/// <summary>
		/// Reads an integer that has to fit into 32 bits.
		/// </summary>
		private static int ReadInt32(AsnReader reader) => reader.TryReadInt32(out var value) ? value : throw new AsnContentException("The number is too large.");

		#endregion

		#region TryRequestAsync

		/// <summary>
		/// Sends the request once and waits for its answer. Not answered means that a retry makes sense.
		/// </summary>
		private async Task<(bool IsAnswered, byte[]? Value)> TryRequestAsync(Socket socket, byte[] request, int requestId, CancellationToken cancellationToken)
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(_timeout);
			var buffer = new byte[2048];

			try
			{
				await socket.SendAsync(request, SocketFlags.None, timeout.Token).ConfigureAwait(false);

				// Keeps listening after an answer with another id, for example a late one to an earlier request.
				while (true)
				{
					var length = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false);
					var (answeredId, value) = ParseResponse(buffer.AsMemory(0, length));
					if (answeredId == requestId) return (true, value);
				}
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				return (false, null);
			}
			catch (SocketException)
			{
				// Nobody listens on the port ("port unreachable"), which can be over in a moment when the printer is starting.
				return (false, null);
			}
			catch (AsnContentException)
			{
				// The printer answers with something else; asking again would not change that.
				return (true, null);
			}
		}

		#endregion

		#endregion
	}
}
