using System;
using System.Text;

namespace Source1;

/// <summary>
/// Source particle definitions, stored as a binary DMX element graph: version 2 (Source 2007 games), or version 5 as
/// Titanfall 2 saves them, whose string table has an int count and whose element types, names and string values are
/// int indices into it rather than inline strings.
/// </summary>
internal sealed partial class PcfFile
{
	internal sealed class Element( string type, string name )
	{
		public string Type { get; } = type;
		public string Name { get; } = name;
		public Dictionary<string, object> Attributes { get; } = new( StringComparer.OrdinalIgnoreCase );
		public string FunctionName
		{
			get
			{
				var name = Text( "functionName", Name );
				return OperatorAliases.GetValueOrDefault( name, name );
			}
		}
		public string Text( string key, string fallback = "" ) => Attributes.GetValueOrDefault( key ) as string ?? fallback;
		public float Number( string key, float fallback = 0 ) => Attributes.GetValueOrDefault( key ) switch { float f => f, int i => i, _ => fallback };
		public bool Boolean( string key, bool fallback = false ) => Attributes.GetValueOrDefault( key ) is bool b ? b : fallback;
		public float[] Vector( string key, params float[] fallback ) => Attributes.GetValueOrDefault( key ) as float[] ?? fallback;
		public IEnumerable<Element> Elements( string key ) => Attributes.GetValueOrDefault( key ) is object[] values ? values.OfType<Element>() : [];
	}

	public IReadOnlyList<Element> Elements { get; }
	private const string SystemType = "DmeParticleSystemDefinition";
	public IEnumerable<Element> Systems => Elements.Where( x => x.Type == SystemType );

	private PcfFile( Element[] elements ) => Elements = elements;

	public static string[] ReadSystemNames( byte[] bytes )
	{
		var names = new List<string>();
		Read( bytes, names );
		return names.ToArray();
	}

	public static PcfFile Read( byte[] bytes ) => Read( bytes, null );

	// Validate the same DMX stream during discovery, without retaining an attribute graph.
	private static PcfFile Read( byte[] bytes, List<string> names )
	{
		using var stream = new MemoryStream( bytes, false );
		using var reader = new BinaryReader( stream, Encoding.UTF8 );
		string Text()
		{
			var start = checked((int)stream.Position);
			var end = Array.IndexOf( bytes, (byte)0, start );
			if ( end < 0 || end - start > 1024 * 1024 ) throw new InvalidDataException( "Invalid DMX string." );
			stream.Position = end + 1;
			return Encoding.UTF8.GetString( bytes, start, end - start );
		}
		int Count( int maximum = 1000000 )
		{
			var count = reader.ReadInt32();
			if ( count < 0 || count > maximum || count > stream.Length - stream.Position ) throw new InvalidDataException( "Invalid DMX collection length." );
			return count;
		}
		byte[] Bytes( int count, bool skip = false )
		{
			if ( count < 0 || count > stream.Length - stream.Position ) throw new InvalidDataException( "Truncated DMX value." );
			if ( !skip && names is null ) return reader.ReadBytes( count );
			stream.Position += count;
			return null;
		}
		// Older effects may use the generic DMX format name instead of PCF.
		var version = Text().Trim() switch
		{
			"<!-- dmx encoding binary 2 format pcf 1 -->" or "<!-- dmx encoding binary 2 format dmx 1 -->" => 2,
			"<!-- dmx encoding binary 3 format pcf 2 -->" => 3,
			"<!-- dmx encoding binary 4 format pcf 2 -->" => 4,
			"<!-- dmx encoding binary 5 format pcf 2 -->" => 5,
			_ => throw new NotSupportedException( "Unsupported binary DMX particle format." )
		};
		var symbols = new string[version >= 4 ? Count() : reader.ReadUInt16()];
		for ( var i = 0; i < symbols.Length; i++ ) symbols[i] = Text();
		string Symbol()
		{
			var index = version >= 5 ? reader.ReadInt32() : reader.ReadUInt16();
			return index >= 0 && index < symbols.Length ? symbols[index] : throw new InvalidDataException( "Invalid DMX string index." );
		}
		var elementCount = Count( 100000 );
		var elements = names is null ? new Element[elementCount] : null;
		for ( var i = 0; i < elementCount; i++ )
		{
			var type = Symbol();
			var name = version >= 4 ? Symbol() : Text();
			if ( elements is not null ) elements[i] = new Element( type, name );
			else if ( type == SystemType ) names.Add( name );
			Bytes( 16, skip: true ); // Persistent element identifier; references below use table indices.
		}
		float Number()
		{
			var number = reader.ReadSingle();
			return float.IsFinite( number ) ? number : throw new InvalidDataException( "Non-finite DMX number." );
		}
		object Value( int type, bool arrayItem = false )
		{
			if ( type is >= 15 and <= 28 )
			{
				var count = Count();
				var values = elements is null ? null : new object[count];
				for ( var i = 0; i < count; i++ )
				{
					var item = Value( type - 14, arrayItem: true );
					if ( values is not null ) values[i] = item;
				}
				return values;
			}
			switch ( type )
			{
				case 1:
					var index = reader.ReadInt32();
					if ( index == -1 ) return null;
					if ( index == -2 ) { Text(); return null; } // External references cannot resolve within a PCF.
					return index >= 0 && index < elementCount ? elements?[index] : throw new InvalidDataException( "Invalid DMX element reference." );
				case 2: return reader.ReadInt32();
				case 3: return Number();
				case 4: return reader.ReadByte() != 0;
				case 5: return version >= 4 && !arrayItem ? Symbol() : Text();
				case 6: return Bytes( Count() );
				case 7: return version >= 3 ? reader.ReadInt32() / 10000f : Bytes( 16 );
				case 8: return Bytes( 4 );
				case >= 9 and <= 14:
					var dimensions = type switch { 9 => 2, 10 or 12 => 3, 11 or 13 => 4, _ => 16 };
					var vector = elements is null ? null : new float[dimensions];
					for ( var i = 0; i < dimensions; i++ )
					{
						var value = Number();
						if ( vector is not null ) vector[i] = value;
					}
					return vector;
				default: throw new InvalidDataException( $"Unsupported DMX attribute type {type}." );
			}
		}
		var scratch = elements is null ? new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase ) : null;
		for ( int element = 0; element < elementCount; element++ )
		{
			scratch?.Clear();
			var attributes = elements?[element].Attributes ?? scratch;
			var count = Count( 10000 );
			for ( var i = 0; i < count; i++ )
			{
				var name = Symbol();
				if ( !attributes.TryAdd( name, Value( reader.ReadByte() ) ) ) throw new InvalidDataException( $"Duplicate DMX attribute '{name}'." );
			}
		}
		if ( stream.Position != stream.Length ) throw new InvalidDataException( "Unexpected trailing DMX data." );
		return elements is null ? null : new PcfFile( elements );
	}
}
