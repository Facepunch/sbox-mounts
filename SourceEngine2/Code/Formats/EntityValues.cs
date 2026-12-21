using Sandbox;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Formats;

// Older lumps mix hash-only keys and named keys. Newer ones supply KV3 values and attributes.
static class EntityValues
{
	public static Dictionary<uint, string> Read( byte[] data )
	{
		using var reader = new BinaryReader( new MemoryStream( data, false ) );
		reader.ReadUInt32(); // version
		var hashed = reader.ReadUInt32();
		var named = reader.ReadUInt32();
		if ( (long)hashed + named > (data.Length - 12) / 9 ) throw new InvalidDataException( "Invalid entity field count" );
		var values = new Dictionary<uint, string>( (int)(hashed + named) );

		for ( int i = 0; i < hashed + named; ++i )
		{
			var key = reader.ReadUInt32();
			if ( i >= hashed ) key = new StringToken( ReadString() ).Value;
			values[key] = reader.ReadUInt32() switch
			{
				1 or 15 => Float( reader.ReadSingle() ),
				2 or 17 or 28 or 30 or 31 or 53 => ReadString(),
				3 or 14 or 39 or 45 or 46 => $"{Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )}",
				4 or 27 => $"{Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )}",
				5 => reader.ReadInt32().ToString( CultureInfo.InvariantCulture ),
				6 => reader.ReadBoolean() ? "true" : "false",
				7 => reader.ReadInt16().ToString( CultureInfo.InvariantCulture ),
				8 => ((char)reader.ReadByte()).ToString(),
				9 => $"{reader.ReadByte()} {reader.ReadByte()} {reader.ReadByte()} {reader.ReadByte()}",
				13 or 16 or 37 or 38 => reader.ReadUInt32().ToString( CultureInfo.InvariantCulture ),
				20 or 21 => SkipMatrix( 64 ),
				22 => SkipMatrix( 48 ),
				25 => $"{Float( reader.ReadSingle() )} {Float( reader.ReadSingle() )}",
				26 => reader.ReadInt64().ToString( CultureInfo.InvariantCulture ),
				33 => reader.ReadUInt64().ToString( CultureInfo.InvariantCulture ),
				34 => Float( reader.ReadDouble() ),
				var type => throw new InvalidDataException( $"Unsupported entity field type {type}" )
			};
		}
		return values;

		string ReadString()
		{
			var start = (int)reader.BaseStream.Position;
			int length = data.AsSpan( start ).IndexOf( (byte)0 );
			if ( length < 0 ) throw new EndOfStreamException();
			reader.BaseStream.Position = start + length + 1;
			return Encoding.UTF8.GetString( data, start, length );
		}

		string SkipMatrix( int size )
		{
			if ( reader.BaseStream.Position + size > data.Length ) throw new EndOfStreamException();
			reader.BaseStream.Position += size;
			return null;
		}
	}

	public static Dictionary<uint, string> Read( KV data )
	{
		var fields = data.GetValueOrDefault( "values" ) as KV ?? data;
		var values = new Dictionary<uint, string>( fields.Count );
		Add( fields );
		if ( data.GetValueOrDefault( "attributes" ) is KV attributes ) Add( attributes );
		return values;

		void Add( KV entries )
		{
			foreach ( var (key, value) in entries )
				values[new StringToken( key ).Value] = value switch
				{
					string text => text,
					bool b => b ? "true" : "false",
					float f => Float( f ),
					double d => Float( d ),
					byte[] { Length: 4 } c => $"{c[0]} {c[1]} {c[2]} {c[3]}",
					object[] { Length: 2 or 3 or 4 } v when v.All( x => x is float or double or long or ulong or int or uint or byte )
						=> string.Join( " ", v.Select( x => Float( Convert.ToSingle( x ) ) ) ),
					IFormattable n => n.ToString( null, CultureInfo.InvariantCulture ),
					_ => null
				};
		}
	}

	static string Float( double value ) => value.ToString( "g6", CultureInfo.InvariantCulture );
}
