using System;
using System.Text;

namespace SithEngine.Sith;

/// <summary>A 256-color RGB palette loaded from a Sith Engine .CMP colormap file.</summary>
public sealed class CmpPalette
{
	private const uint CmpMagic = 0x20504D43; // "CMP "
	private const int HeaderSize = 64;
	private const int PaletteBytes = 256 * 3;

	public Vector3 Tint { get; }
	public uint Flags { get; }

	// 256 * 3 bytes: R, G, B
	private readonly byte[] _rgb;

	private CmpPalette( byte[] rgb, uint flags, Vector3 tint )
	{
		_rgb = rgb;
		Flags = flags;
		Tint = tint;
	}

	public static CmpPalette Parse( ReadOnlySpan<byte> data, string name = null )
	{
		if ( data.Length < HeaderSize + PaletteBytes )
			throw new InvalidDataException( $"{name ?? "CMP"}: file too small ({data.Length} bytes)." );

		using var ms = new MemoryStream( data.ToArray(), writable: false );
		using var reader = new BinaryReader( ms, Encoding.ASCII );

		uint magic = reader.ReadUInt32();
		if ( magic != CmpMagic )
			throw new InvalidDataException( $"{name ?? "CMP"}: invalid CMP magic 0x{magic:X8}." );

		uint version = reader.ReadUInt32();
		if ( version is not 0x1E and not 0x14 )
			throw new InvalidDataException( $"{name ?? "CMP"}: unsupported CMP version 0x{version:X}." );

		uint flags = reader.ReadUInt32();
		float tintR = reader.ReadSingle();
		float tintG = reader.ReadSingle();
		float tintB = reader.ReadSingle();

		ms.Position = HeaderSize;
		var rgb = reader.ReadBytes( PaletteBytes );
		if ( rgb.Length != PaletteBytes )
			throw new EndOfStreamException( $"{name ?? "CMP"}: truncated palette." );

		return new CmpPalette( rgb, flags, new Vector3( tintR, tintG, tintB ) );
	}

	public static CmpPalette FromRgb768( ReadOnlySpan<byte> rgb )
	{
		if ( rgb.Length < PaletteBytes )
			throw new InvalidDataException( "Embedded palette is shorter than 768 bytes." );

		return new CmpPalette( rgb[..PaletteBytes].ToArray(), 0, Vector3.Zero );
	}

	public void GetRgb( int index, out byte r, out byte g, out byte b )
	{
		int i = Math.Clamp( index, 0, 255 ) * 3;
		r = _rgb[i];
		g = _rgb[i + 1];
		b = _rgb[i + 2];
	}
}
