using System.Buffers.Binary;

namespace BrotherQl
{
	/// <summary>
	/// Turns a label image into a print job for Brother QL-1100 series printers. All commands are described in Brother's
	/// "Raster Command Reference QL-1100/1110NWB/1115NWB".
	/// </summary>
	public static class RasterEncoder
	{
		#region Constants + Static Fields

		/// <summary>
		/// Bytes of one uncompressed raster line, one bit per pin.
		/// </summary>
		public const int BytesPerLine = HeadPins / 8;

		/// <summary>
		/// Pins of the print head.
		/// </summary>
		public const int HeadPins = 1296;

		/// <summary>
		/// Longest print area in dots (3 m).
		/// </summary>
		public const int MaxLengthDots = 35434;

		/// <summary>
		/// Shortest print area in dots (25.4 mm).
		/// </summary>
		public const int MinLengthDots = 301;

		/// <summary>
		/// Zero bytes before the job: they flush whatever an earlier, interrupted job left in the printer.
		/// </summary>
		private const int InvalidateBytes = 350;

		/// <summary>
		/// Most bytes one PackBits run can stand for.
		/// </summary>
		private const int MaxPackBitsRun = 128;

		/// <summary>
		/// Shortest repetition worth its own run. A repetition of two costs as much as it saves and would split the run of
		/// different bytes around it, which needs one more length byte.
		/// </summary>
		private const int MinPackBitsRepeat = 3;

		#endregion

		#region Public Methods

		#region Encode

		/// <summary>
		/// Builds the complete job: every copy is a page of its own and is cut.
		/// </summary>
		/// <param name="label">The label as it is read; its height is the print area of the roll, its width runs along the tape.</param>
		/// <param name="roll">The loaded roll; only endless tape.</param>
		/// <param name="count">Number of copies.</param>
		/// <returns>The bytes to send to the printer.</returns>
		/// <exception cref="ArgumentException">The label does not fit the roll, or the roll or count cannot be printed.</exception>
		public static byte[] Encode(MonochromeImage label, LabelRoll roll, int count = 1)
		{
			ArgumentNullException.ThrowIfNull(label);
			ArgumentNullException.ThrowIfNull(roll);
			Validate(label, roll, count);

			// All copies are equal, so the lines are only encoded once.
			var lines = EncodeLines(label, roll);

			using var job = new MemoryStream(InvalidateBytes + 2 + count * (lines.Length + 64));
			job.Write(new byte[InvalidateBytes]);
			job.Write([0x1B, 0x40]); // ESC @: initialize

			for (var page = 0; page < count; page++)
			{
				WritePageHeader(job, roll, label.Width, isFirstPage: page == 0);
				job.Write(lines);
				job.WriteByte(page == count - 1 ? (byte)0x1A : (byte)0x0C); // print and feed out / print, more pages follow
			}

			return job.ToArray();
		}

		#endregion

		#endregion

		#region Private Methods

		#region EncodeLines

		/// <summary>
		/// Encodes the raster lines of one label: every column of the image is one line across the tape.
		/// </summary>
		private static byte[] EncodeLines(MonochromeImage label, LabelRoll roll)
		{
			using var lines = new MemoryStream();
			var pins = new byte[BytesPerLine];

			for (var x = 0; x < label.Width; x++)
			{
				FillLine(pins, label, roll, x);

				if (!pins.AsSpan().ContainsAnyExcept((byte)0))
				{
					lines.WriteByte(0x5A); // Z: empty line
					continue;
				}

				var packed = PackBits(pins);
				lines.Write([0x67, 0x00, (byte)packed.Length]); // g: raster line
				lines.Write(packed);
			}

			return lines.ToArray();
		}

		#endregion

		#region FillLine

		/// <summary>
		/// Sets the pins of one raster line, the first pin in the highest bit of the first byte.
		/// </summary>
		/// <remarks>
		/// Why the text is readable and not mirrored:
		/// <list type="number">
		/// <item>Turning the label by 90 degrees clockwise moves the dot (x, y) to the position H - 1 - y across the tape and to line x
		/// along it (H = height of the label). This is a real rotation. The obvious "position y, line x" only swaps the axes, which is a
		/// rotation plus a reflection, and would come out as mirror writing.</item>
		/// <item>The print area starts behind the left margin: pin = left + H - 1 - y.</item>
		/// <item>The printer expects each line mirrored, the last pin first: bit = 1295 - pin. As left + H + right = 1296, this is
		/// right + y.</item>
		/// </list>
		/// So the two reflections cancel out and the rows of the label can be written from top to bottom behind the right margin.
		/// </remarks>
		private static void FillLine(byte[] pins, MonochromeImage label, LabelRoll roll, int x)
		{
			Array.Clear(pins);

			for (var y = 0; y < label.Height; y++)
			{
				if (!label[x, y]) continue;

				var bit = roll.RightMarginPins + y;
				pins[bit / 8] |= (byte)(0x80 >> (bit % 8));
			}
		}

		#endregion

		#region GetRepeatLength

		/// <summary>
		/// Counts how often the byte at the position repeats, at most one run long.
		/// </summary>
		private static int GetRepeatLength(byte[] data, int start)
		{
			var end = start + 1;
			while (end < data.Length && end - start < MaxPackBitsRun && data[end] == data[start]) end++;

			return end - start;
		}

		#endregion

		#region PackBits

		/// <summary>
		/// Compresses one line with PackBits ("TIFF" in the manual).
		/// </summary>
		/// <remarks>
		/// The manual wants a line that grows beyond 162 bytes sent as "all different" in 163 bytes, one length byte included. PackBits
		/// has no such form: a run of different bytes has at most 128 bytes, and the length byte 161 would mean "repeat the next byte
		/// 96 times". The open source drivers (brother_ql, ptouch) therefore split it into two runs, and so does this code. That is valid
		/// PackBits and at most 164 bytes long, which still fits the length byte of the command. It cannot happen with a real roll
		/// anyway: even the widest (103 mm, 1200 pins) leaves enough white bytes at both ends to stay below 162.
		/// </remarks>
		private static byte[] PackBits(byte[] data)
		{
			using var packed = new MemoryStream();
			var position = 0;

			while (position < data.Length)
			{
				var repeat = GetRepeatLength(data, position);
				if (repeat >= MinPackBitsRepeat)
				{
					packed.WriteByte((byte)(257 - repeat)); // -(repeat - 1) as a signed byte
					packed.WriteByte(data[position]);
					position += repeat;
					continue;
				}

				var start = position;
				while (position < data.Length && position - start < MaxPackBitsRun && GetRepeatLength(data, position) < MinPackBitsRepeat) position++;

				packed.WriteByte((byte)(position - start - 1));
				packed.Write(data, start, position - start);
			}

			return packed.ToArray();
		}

		#endregion

		#region Validate

		/// <summary>
		/// Refuses everything the printer would answer with an error or print in the wrong place.
		/// </summary>
		private static void Validate(MonochromeImage label, LabelRoll roll, int count)
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

			// A die-cut job has to name the length of the label, which LabelRoll does not know yet.
			if (roll.Type != MediaType.Endless) throw new ArgumentException("Only endless rolls can be printed.", nameof(roll));
			if (roll.LeftMarginPins + roll.PrintablePins + roll.RightMarginPins != HeadPins) throw new ArgumentException($"The pins of the roll do not add up to {HeadPins}.", nameof(roll));
			if (label.Height != roll.PrintablePins) throw new ArgumentException($"The label is {label.Height} dots high, the roll needs {roll.PrintablePins}.", nameof(label));
			if (label.Width is < MinLengthDots or > MaxLengthDots) throw new ArgumentException($"The label is {label.Width} dots long, allowed are {MinLengthDots} to {MaxLengthDots}.", nameof(label));
			if (label.Black.Length != label.Width * label.Height) throw new ArgumentException("The number of dots does not match the size of the label.", nameof(label));
		}

		#endregion

		#region WritePageHeader

		/// <summary>
		/// Writes the commands in front of the raster lines of a page.
		/// </summary>
		private static void WritePageHeader(MemoryStream job, LabelRoll roll, int lineCount, bool isFirstPage)
		{
			Span<byte> lineCountBytes = stackalloc byte[4];
			BinaryPrimitives.WriteInt32LittleEndian(lineCountBytes, lineCount);
			Span<byte> marginBytes = stackalloc byte[2];
			BinaryPrimitives.WriteUInt16LittleEndian(marginBytes, LabelRoll.FeedMarginDots);

			job.Write([0x1B, 0x69, 0x61, 0x01]); // ESC i a: raster mode
			job.Write([0x1B, 0x69, 0x21, 0x00]); // ESC i !: automatic status messages (the default)

			// ESC i z: recovery on, priority to quality, and length, width and type are checked against the loaded roll.
			job.Write([0x1B, 0x69, 0x7A, 0x80 | 0x40 | 0x08 | 0x04 | 0x02]);
			job.Write([0x0A, (byte)roll.WidthMm, 0x00]); // endless tape, width, no label length
			job.Write(lineCountBytes);
			job.Write([isFirstPage ? (byte)0 : (byte)1, 0x00]);

			job.Write([0x1B, 0x69, 0x4D, 0x40]); // ESC i M: auto cut
			job.Write([0x1B, 0x69, 0x41, 0x01]); // ESC i A: cut every label
			job.Write([0x1B, 0x69, 0x4B, 0x08]); // ESC i K: cut at the end, 300 dpi along the tape
			job.Write([0x1B, 0x69, 0x64]); // ESC i d: blank margin before and after the print area
			job.Write(marginBytes);
			job.Write([0x4D, 0x02]); // M: PackBits compression
		}

		#endregion

		#endregion
	}
}
