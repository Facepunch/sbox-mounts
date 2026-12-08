using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal sealed record UnrealWetTexture( int SourceTexture, int FallbackMaterial, int Width, int Height,
	byte WaveAmplitude, byte PrimeCount, float MaxFrameRate, bool AlphaTexture, UnrealWetTexture.Drop[] Drops )
{
	internal enum DropType : byte { PhaseSpot = 1, VerticalLine = 9, HorizontalOscillator = 12 }

	internal struct Drop
	{
		public DropType Type;
		public byte Depth, X, Y, A, B, C, D;
	}

	public static UnrealWetTexture Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		Span<Drop> slots = stackalloc Drop[256];
		slots.Clear();
		int source = 0, fallback = 0, width = 0, height = 0, count = -1;
		byte amplitude = 0, prime = 0;
		float rate = 0;
		bool alpha = false;
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "SourceTexture": source = reader.ReadIndex(); break;
				case "FallbackMaterial": fallback = reader.ReadIndex(); break;
				case "USize": width = reader.ReadInt32(); break;
				case "VSize": height = reader.ReadInt32(); break;
				case "bAlphaTexture": alpha = tag.BoolValue; break;
				case "WaveAmp": amplitude = reader.ReadByte(); break;
				case "PrimeCount": prime = reader.ReadByte(); break;
				case "MaxFrameRate": rate = reader.ReadSingle(); break;
				case "NumDrops":
					count = reader.ReadInt32();
					if ( (uint)count > slots.Length ) throw new InvalidDataException( "Invalid water drop count." );
					break;
				case "Drops":
					if ( (uint)tag.ArrayIndex >= slots.Length ) throw new InvalidDataException( "Invalid water drop index." );
					// Saved textures can retain editor slots beyond the active drop count.
					if ( count < 0 || tag.ArrayIndex < count ) ReadDrop( reader, package, tag.End, ref slots[tag.ArrayIndex] );
					break;
			}
			stream.Position = tag.End;
		}
		return new( source, fallback, width, height, amplitude, prime, rate, alpha, slots[..Math.Max( count, 0 )].ToArray() );
	}

	static void ReadDrop( ExportReader reader, UnrealPackage package, long end, ref Drop drop )
	{
		while ( PropertyTag.Read( reader, package.Names, end, out var field ) )
		{
			if ( field.Type == 1 && field.End - reader.BaseStream.Position == 1 )
			{
				byte value = reader.ReadByte();
				switch ( field.Name )
				{
					case "Type": drop.Type = (DropType)value; break;
					case "depth": case "Depth": drop.Depth = value; break;
					case "X": drop.X = value; break;
					case "Y": drop.Y = value; break;
					case "ByteA": drop.A = value; break;
					case "ByteB": drop.B = value; break;
					case "ByteC": drop.C = value; break;
					case "ByteD": drop.D = value; break;
				}
			}
			reader.BaseStream.Position = field.End;
		}
	}
}
