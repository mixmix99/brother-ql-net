using System.Buffers.Binary;
using Xunit;

namespace BrotherQl.Tests
{
	/// <summary>
	/// Unit tests for the print jobs of Brother printers (RasterEncoder). The jobs are read back by a small decoder of their own.
	/// </summary>
	public class RasterEncoderTests
	{
		#region Nested Records

		/// <summary>
		/// A page of a decoded job.
		/// </summary>
		/// <param name="Header">Everything in front of the first raster line.</param>
		/// <param name="Lines">The uncompressed raster lines.</param>
		/// <param name="PackedLengths">Length of each compressed line, 0 for the command "empty line".</param>
		/// <param name="End">The print command.</param>
		private sealed record Page(byte[] Header, List<byte[]> Lines, List<int> PackedLengths, byte End);

		#endregion

		#region Constants + Static Fields

		private const int HeadPins = 1296;

		/// <summary>
		/// Length of the zero bytes and the initialization in front of the first page.
		/// </summary>
		private const int JobHeaderLength = 350 + 2;

		/// <summary>
		/// Length of everything in front of the raster lines of a page.
		/// </summary>
		private const int PageHeaderLength = 4 + 4 + 13 + 4 + 4 + 4 + 5 + 2;

		private static readonly LabelRoll Roll29 = GetRoll(29);

		private static readonly LabelRoll Roll38 = GetRoll(38);

		#endregion

		#region Public Methods

		#region Encode_CopiesHaveTheSameLines

		/// <summary>
		/// Ensures every copy is a complete page with the same lines.
		/// </summary>
		[Fact]
		public void Encode_CopiesHaveTheSameLines()
		{
			var pages = Decode(RasterEncoder.Encode(CreateNoise(Roll38, 320), Roll38, 4));

			Assert.Equal(4, pages.Count);
			Assert.All(pages, page => Assert.Equal(pages[0].Lines, page.Lines));
		}

		#endregion

		#region Encode_EmptyLines_AreSingleBytes

		/// <summary>
		/// Ensures an all-white line is the single byte 5A and still counts as a line.
		/// </summary>
		[Fact]
		public void Encode_EmptyLines_AreSingleBytes()
		{
			var job = RasterEncoder.Encode(CreateLabel(Roll29, 301, (x, y) => x == 300 && y == 0), Roll29, 1);

			var lines = job[(JobHeaderLength + PageHeaderLength)..];
			Assert.All(lines[..300], value => Assert.Equal(0x5A, value));
			Assert.Equal(0x67, lines[300]);
			Assert.Equal(0x00, lines[301]);
			Assert.Equal(301, Assert.Single(Decode(job)).Lines.Count);
		}

		#endregion

		#region Encode_InvalidInput_Throws

		/// <summary>
		/// Ensures labels that do not fit, rolls that cannot be printed and counts below one are refused.
		/// </summary>
		[Fact]
		public void Encode_InvalidInput_Throws()
		{
			var label = CreateLabel(Roll29, 400, (_, _) => false);

			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(label, Roll38, 1));
			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(CreateLabel(Roll29, 300, (_, _) => false), Roll29, 1));
			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(CreateLabel(Roll29, 35435, (_, _) => false), Roll29, 1));
			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(label with { Black = new bool[10] }, Roll29, 1));
			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(label, Roll29 with { LeftMarginPins = 1 }, 1));
			Assert.Throws<ArgumentException>(() => RasterEncoder.Encode(label, Roll29 with { Type = MediaType.DieCut }, 1));
			Assert.Throws<ArgumentOutOfRangeException>(() => RasterEncoder.Encode(label, Roll29, 0));
		}

		#endregion

		#region Encode_LengthLimits_AreAccepted

		/// <summary>
		/// Ensures the shortest and the longest label are accepted and their number of lines is written correctly.
		/// </summary>
		[Theory]
		[InlineData(301, "2D010000")]
		[InlineData(35434, "6A8A0000")]
		public void Encode_LengthLimits_AreAccepted(int length, string lineCount)
		{
			var page = Assert.Single(Decode(RasterEncoder.Encode(CreateLabel(Roll29, length, (_, _) => false), Roll29, 1)));

			Assert.Equal(length, page.Lines.Count);
			Assert.Equal(lineCount, Convert.ToHexString(page.Header[15..19]));
		}

		#endregion

		#region Encode_OnePage_HasTheExactHeader

		/// <summary>
		/// Compares the start of a job byte by byte with Brother's manual.
		/// </summary>
		[Fact]
		public void Encode_OnePage_HasTheExactHeader()
		{
			var job = RasterEncoder.Encode(CreateLabel(Roll38, 1010, (_, _) => false), Roll38, 1);

			Assert.All(job[..350], value => Assert.Equal(0, value));
			Assert.Equal("1B40", Convert.ToHexString(job[350..352]));
			Assert.Equal(
				"1B696101" + "1B692100" + "1B697ACE0A2600F20300000000" + "1B694D40" + "1B694101" + "1B694B08" + "1B69642300" + "4D02",
				Convert.ToHexString(job[JobHeaderLength..(JobHeaderLength + PageHeaderLength)]));
			Assert.Equal(JobHeaderLength + PageHeaderLength + 1010 + 1, job.Length);
			Assert.Equal(0x1A, job[^1]);
		}

		#endregion

		#region Encode_PageFlagsAndPrintCommands

		/// <summary>
		/// Ensures only the first page is marked as the first one and only the last page ends with "print and feed".
		/// </summary>
		[Fact]
		public void Encode_PageFlagsAndPrintCommands()
		{
			var pages = Decode(RasterEncoder.Encode(CreateNoise(Roll29, 301), Roll29, 3));

			Assert.Equal([0, 1, 1], pages.Select(page => (int)page.Header[19]));
			Assert.Equal([0x0C, 0x0C, 0x1A], pages.Select(page => (int)page.End));
			Assert.All(pages, page => Assert.Equal(29, page.Header[13]));
		}

		#endregion

		#region Encode_PinPositions

		/// <summary>
		/// Ensures a black label covers exactly the print area: behind the right margin, as lines are sent from the last pin on.
		/// </summary>
		[Theory]
		[InlineData(12, 74, 106)]
		[InlineData(29, 50, 306)]
		[InlineData(38, 56, 413)]
		public void Encode_PinPositions(int widthMm, int firstBit, int bitCount)
		{
			var roll = GetRoll(widthMm);
			var page = Assert.Single(Decode(RasterEncoder.Encode(CreateLabel(roll, 301, (_, _) => true), roll, 1)));

			Assert.All(page.Lines, line => Assert.Equal(Enumerable.Range(firstBit, bitCount), Enumerable.Range(0, HeadPins).Where(bit => IsSet(line, bit))));
		}

		#endregion

		#region Encode_Text_IsReadableAndNotMirrored

		/// <summary>
		/// Prints an "F" on virtual paper and ensures that turning the paper gives the label back, while its mirror image never appears.
		/// </summary>
		[Theory]
		[InlineData(12)]
		[InlineData(29)]
		[InlineData(38)]
		public void Encode_Text_IsReadableAndNotMirrored(int widthMm)
		{
			const int length = 420;
			var roll = GetRoll(widthMm);
			var letter = CreateLabel(roll, length, IsLetterF);
			var mirrored = CreateLabel(roll, length, (x, y) => IsLetterF(length - 1 - x, y));
			var page = Assert.Single(Decode(RasterEncoder.Encode(letter, roll, 1)));

			// The head prints the lines one below the other. The last pin is sent first, so pin p is bit 1295 - p.
			var paper = new MonochromeImage(roll.PrintablePins, page.Lines.Count, new bool[roll.PrintablePins * page.Lines.Count]);
			for (var line = 0; line < paper.Height; line++)
				for (var pin = 0; pin < paper.Width; pin++)
					paper.Black[line * paper.Width + pin] = IsSet(page.Lines[line], HeadPins - 1 - (roll.LeftMarginPins + pin));

			var turned = new List<MonochromeImage> { paper };
			for (var turn = 0; turn < 3; turn++) turned.Add(RotateClockwise(turned[^1]));

			Assert.Single(turned, image => IsSame(image, letter));
			Assert.DoesNotContain(turned, image => IsSame(image, mirrored));
		}

		#endregion

		#region Encode_WorstCaseLine_IsSplitIntoValidRuns

		/// <summary>
		/// Ensures a line without any repetition over the whole head stays valid PackBits: two runs, 164 bytes.
		/// </summary>
		[Fact]
		public void Encode_WorstCaseLine_IsSplitIntoValidRuns()
		{
			var roll = new LabelRoll(MediaType.Endless, 110, 0, HeadPins, 0);
			var label = CreateLabel(roll, 301, (_, y) => ((y / 8 + 1) >> (y % 8) & 1) == 1);
			var page = Assert.Single(Decode(RasterEncoder.Encode(label, roll, 1)));

			Assert.All(page.PackedLengths, length => Assert.Equal(164, length));
			AssertLines(label, roll, page);
		}

		#endregion

		#region PackBits_RoundTrip

		/// <summary>
		/// Ensures lines with all kinds of repetitions are read back unchanged, from noise to large areas, on the widest roll there is.
		/// </summary>
		[Theory]
		[InlineData(1)]
		[InlineData(8)]
		[InlineData(24)]
		[InlineData(200)]
		[InlineData(1200)]
		public void PackBits_RoundTrip(int blockSize)
		{
			var random = new Random(blockSize);
			var roll = new LabelRoll(MediaType.Endless, 103, 58, 1200, 38);
			var blocksPerLine = 1200 / blockSize;
			var blocks = Enumerable.Range(0, 400 * blocksPerLine).Select(_ => random.Next(2) == 1).ToArray();
			var label = CreateLabel(roll, 400, (x, y) => blocks[x * blocksPerLine + y / blockSize]);
			var page = Assert.Single(Decode(RasterEncoder.Encode(label, roll, 1)));

			AssertLines(label, roll, page);

			// The margins of a real roll keep even noise below the length of an uncompressed line.
			Assert.All(page.PackedLengths, length => Assert.InRange(length, 0, 162));
		}

		#endregion

		#endregion

		#region Private Methods

		#region AssertLines

		/// <summary>
		/// Compares the raster lines with the columns of the label.
		/// </summary>
		private static void AssertLines(MonochromeImage label, LabelRoll roll, Page page)
		{
			Assert.Equal(label.Width, page.Lines.Count);

			for (var x = 0; x < label.Width; x++)
			{
				var expected = Enumerable.Range(0, label.Height).Where(y => label[x, y]).Select(y => y + roll.RightMarginPins);
				Assert.Equal(expected, Enumerable.Range(0, HeadPins).Where(bit => IsSet(page.Lines[x], bit)));
			}
		}

		#endregion

		#region CreateLabel

		/// <summary>
		/// Draws a label for a roll.
		/// </summary>
		private static MonochromeImage CreateLabel(LabelRoll roll, int width, Func<int, int, bool> isBlack)
		{
			var black = new bool[width * roll.PrintablePins];
			for (var index = 0; index < black.Length; index++) black[index] = isBlack(index % width, index / width);

			return new MonochromeImage(width, roll.PrintablePins, black);
		}

		#endregion

		#region CreateNoise

		/// <summary>
		/// Creates a label with random dots.
		/// </summary>
		private static MonochromeImage CreateNoise(LabelRoll roll, int width)
		{
			var random = new Random(1);
			return CreateLabel(roll, width, (_, _) => random.Next(2) == 1);
		}

		#endregion

		#region Decode

		/// <summary>
		/// Splits a job into its pages and unpacks the raster lines.
		/// </summary>
		private static List<Page> Decode(byte[] job)
		{
			var pages = new List<Page>();
			var position = JobHeaderLength;

			while (position < job.Length)
			{
				var header = job[position..(position + PageHeaderLength)];
				position += PageHeaderLength;
				var lines = new List<byte[]>();
				var packedLengths = new List<int>();

				while (job[position] is 0x5A or 0x67)
				{
					if (job[position++] == 0x5A)
					{
						lines.Add(new byte[HeadPins / 8]);
						packedLengths.Add(0);
						continue;
					}

					Assert.Equal(0x00, job[position]);
					int length = job[position + 1];
					lines.Add(Unpack(job.AsSpan(position + 2, length)));
					packedLengths.Add(length);
					position += 2 + length;
				}

				Assert.Equal(lines.Count, BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(15)));
				pages.Add(new Page(header, lines, packedLengths, job[position++]));
			}

			return pages;
		}

		#endregion

		#region GetRoll

		/// <summary>
		/// Finds a supported roll by its width.
		/// </summary>
		private static LabelRoll GetRoll(int widthMm) => LabelRoll.Supported.Single(roll => roll.WidthMm == widthMm);

		#endregion

		#region IsLetterF

		/// <summary>
		/// The letter "F": it has no symmetry, so every turned or mirrored version looks different.
		/// </summary>
		private static bool IsLetterF(int x, int y)
		{
			var isStem = x is >= 100 and < 140 && y is >= 40 and < 260;
			var isTopBar = x is >= 100 and < 300 && y is >= 40 and < 80;
			var isMiddleBar = x is >= 100 and < 240 && y is >= 130 and < 170;
			return isStem || isTopBar || isMiddleBar;
		}

		#endregion

		#region IsSame

		/// <summary>
		/// Compares two images dot by dot.
		/// </summary>
		private static bool IsSame(MonochromeImage first, MonochromeImage second) =>
			first.Width == second.Width && first.Height == second.Height && first.Black.AsSpan().SequenceEqual(second.Black);

		#endregion

		#region IsSet

		/// <summary>
		/// Reads a bit of a line, the highest bit of the first byte is number 0.
		/// </summary>
		private static bool IsSet(byte[] line, int bit) => (line[bit / 8] & (0x80 >> (bit % 8))) != 0;

		#endregion

		#region RotateClockwise

		/// <summary>
		/// Turns an image like a sheet of paper: its left column, read from the bottom, becomes the top row.
		/// </summary>
		private static MonochromeImage RotateClockwise(MonochromeImage image)
		{
			var black = new bool[image.Black.Length];
			for (var y = 0; y < image.Width; y++)
				for (var x = 0; x < image.Height; x++)
					black[y * image.Height + x] = image[y, image.Height - 1 - x];

			return new MonochromeImage(image.Height, image.Width, black);
		}

		#endregion

		#region Unpack

		/// <summary>
		/// Unpacks a PackBits line and ensures it has the full width of the head.
		/// </summary>
		private static byte[] Unpack(ReadOnlySpan<byte> packed)
		{
			var line = new List<byte>();
			var position = 0;

			while (position < packed.Length)
			{
				var length = unchecked((sbyte)packed[position++]);
				Assert.NotEqual(sbyte.MinValue, length); // reserved, decoders skip it

				if (length < 0)
				{
					line.AddRange(Enumerable.Repeat(packed[position++], 1 - length));
					continue;
				}

				line.AddRange(packed.Slice(position, length + 1).ToArray());
				position += length + 1;
			}

			Assert.Equal(HeadPins / 8, line.Count);
			return [.. line];
		}

		#endregion

		#endregion
	}
}
