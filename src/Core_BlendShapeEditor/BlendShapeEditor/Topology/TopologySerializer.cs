using System;
using System.Collections.Generic;
using System.IO;

namespace BlendShapeEditor.Topology
{
	/// Compact binary form of subdivision records for card and scene extended data. Face selections are the
	/// bulk of it, so they are stored as runs of consecutive faces with variable-length integers.
	public static class TopologySerializer
	{
		private const byte FormatVersion = 2;
		private const byte FirstFormatVersion = 1;
		private const int MaxRecords = 4096;
		private const int MaxLevels = 32;
		private const int MaxRuns = 1 << 20;
		private const int MaxFaces = 1 << 22;

		public static byte[] Write(SubdivisionData data)
		{
			using (var stream = new MemoryStream())
			using (var writer = new BinaryWriter(stream))
			{
				writer.Write(FormatVersion);
				WriteData(writer, data);
				writer.Flush();
				return stream.ToArray();
			}
		}

		/// Returns null if the bytes are not a valid, supported payload. Never throws on bad input.
		public static SubdivisionData Read(byte[] bytes)
		{
			if (bytes == null || bytes.Length == 0)
				return null;
			try
			{
				using (var reader = new BinaryReader(new MemoryStream(bytes)))
				{
					byte version = reader.ReadByte();
					return IsSupported(version) ? ReadData(reader, version) : null;
				}
			}
			catch (Exception exception) when (IsMalformedInput(exception))
			{
				BlendShapeEditorPlugin.Logger.LogWarning("Ignoring unreadable subdivision data: " + exception.Message);
				return null;
			}
		}

		/// Studio scenes hold one payload per object, keyed by the object's scene id.
		public static byte[] WriteScene(IDictionary<int, SubdivisionData> items)
		{
			using (var stream = new MemoryStream())
			using (var writer = new BinaryWriter(stream))
			{
				writer.Write(FormatVersion);
				WriteVarInt(writer, items.Count);
				foreach (KeyValuePair<int, SubdivisionData> item in items)
				{
					WriteVarInt(writer, item.Key);
					WriteData(writer, item.Value);
				}
				writer.Flush();
				return stream.ToArray();
			}
		}

		public static Dictionary<int, SubdivisionData> ReadScene(byte[] bytes)
		{
			if (bytes == null || bytes.Length == 0)
				return null;
			try
			{
				using (var reader = new BinaryReader(new MemoryStream(bytes)))
				{
					byte version = reader.ReadByte();
					if (!IsSupported(version))
						return null;
					int count = ReadCount(reader, MaxRecords);
					var items = new Dictionary<int, SubdivisionData>(count);
					for (var i = 0; i < count; i++)
						items[ReadVarInt(reader)] = ReadData(reader, version);
					return items;
				}
			}
			catch (Exception exception) when (IsMalformedInput(exception))
			{
				BlendShapeEditorPlugin.Logger.LogWarning("Ignoring unreadable subdivision scene data: " + exception.Message);
				return null;
			}
		}

		private static bool IsSupported(byte version)
		{
			return version >= FirstFormatVersion && version <= FormatVersion;
		}

		private static bool IsMalformedInput(Exception exception)
		{
			return exception is IOException || exception is InvalidDataException || exception is FormatException ||
			       exception is ArgumentException;
		}

		private static void WriteData(BinaryWriter writer, SubdivisionData data)
		{
			WriteVarInt(writer, data.Records.Count);
			foreach (SubdivisionRecord record in data.Records)
			{
				writer.Write(record.RendererPath);
				WriteVarInt(writer, record.SourceVertexCount);
				WriteVarInt(writer, record.SourceTriangleCount);
				WriteVarInt(writer, record.ResultVertexCount);
				writer.Write(record.WeldTolerance);
				WriteVarInt(writer, record.Levels.Count);
				foreach (FaceSelection level in record.Levels)
				{
					writer.Write((byte)level.Kind);
					if (level.Kind == FaceSelectionKind.Listed)
						WriteRuns(writer, level.Faces);
				}
			}
		}

		private static SubdivisionData ReadData(BinaryReader reader, byte version)
		{
			var data = new SubdivisionData();
			int recordCount = ReadCount(reader, MaxRecords);
			for (var r = 0; r < recordCount; r++)
			{
				var record = new SubdivisionRecord
				{
					RendererPath = reader.ReadString(),
					SourceVertexCount = ReadVarInt(reader),
					SourceTriangleCount = ReadVarInt(reader),
					ResultVertexCount = ReadVarInt(reader)
				};
				// Version 1 predates seam-following; zero reproduces how those subdivisions were made.
				record.WeldTolerance = version >= 2 ? reader.ReadSingle() : 0f;
				int levelCount = ReadCount(reader, MaxLevels);
				for (var l = 0; l < levelCount; l++)
					record.Levels.Add(ReadSelection(reader));
				data.Records.Add(record);
			}
			return data;
		}

		private static FaceSelection ReadSelection(BinaryReader reader)
		{
			switch ((FaceSelectionKind)reader.ReadByte())
			{
				case FaceSelectionKind.All:
					return FaceSelection.All;
				case FaceSelectionKind.Inherited:
					return FaceSelection.Inherited;
				case FaceSelectionKind.Listed:
					return FaceSelection.FromSortedUnique(ReadRuns(reader));
				default:
					throw new InvalidDataException("Unknown face selection kind.");
			}
		}

		/// Sorted faces become (gap since the previous run, run length - 1) pairs.
		private static void WriteRuns(BinaryWriter writer, int[] faces)
		{
			var runStarts = new List<int>();
			var runLengths = new List<int>();
			for (var i = 0; i < faces.Length; i++)
			{
				if (i > 0 && faces[i] == faces[i - 1] + 1)
				{
					runLengths[runLengths.Count - 1]++;
					continue;
				}
				runStarts.Add(faces[i]);
				runLengths.Add(1);
			}

			WriteVarInt(writer, runStarts.Count);
			var previousEnd = 0;
			for (var run = 0; run < runStarts.Count; run++)
			{
				WriteVarInt(writer, runStarts[run] - previousEnd);
				WriteVarInt(writer, runLengths[run] - 1);
				previousEnd = runStarts[run] + runLengths[run];
			}
		}

		private static int[] ReadRuns(BinaryReader reader)
		{
			int runCount = ReadCount(reader, MaxRuns);
			var faces = new List<int>();
			var previousEnd = 0;
			for (var run = 0; run < runCount; run++)
			{
				long start = (long)previousEnd + ReadVarInt(reader);
				long length = (long)ReadVarInt(reader) + 1;
				if (start + length > int.MaxValue || faces.Count + length > MaxFaces)
					throw new InvalidDataException("Face run is out of range.");
				for (var face = 0; face < length; face++)
					faces.Add((int)start + face);
				previousEnd = (int)(start + length);
			}
			return faces.ToArray();
		}

		private static int ReadCount(BinaryReader reader, int limit)
		{
			int count = ReadVarInt(reader);
			if (count > limit)
				throw new InvalidDataException("Count " + count + " exceeds the limit of " + limit + ".");
			return count;
		}

		private static void WriteVarInt(BinaryWriter writer, int value)
		{
			var remaining = (uint)value;
			while (remaining >= 0x80)
			{
				writer.Write((byte)(remaining | 0x80));
				remaining >>= 7;
			}
			writer.Write((byte)remaining);
		}

		private static int ReadVarInt(BinaryReader reader)
		{
			uint value = 0;
			for (var shift = 0; shift < 35; shift += 7)
			{
				byte next = reader.ReadByte();
				value |= (uint)(next & 0x7F) << shift;
				if ((next & 0x80) == 0)
				{
					if (value > int.MaxValue)
						throw new InvalidDataException("Integer is out of range.");
					return (int)value;
				}
			}
			throw new InvalidDataException("Integer is too long.");
		}
	}
}
