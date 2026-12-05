using System;
using System.Text;

namespace Source1.Vtmb;

internal readonly record struct MapProp( string Model, string Name, Vector3 Position, Angles Angles, int Skin, int Solid, uint Flags = 0,
	ushort[] Leaves = null, float FadeMax = 0, Vector3? Lighting = null );

internal partial class BspFile
{
	private const int StaticPropLump = 0x73707270; // "sprp", stored byte-reversed on disk
	private const int DetailPropLump = 0x64707270; // "dprp"

	public MapProp[] StaticProps { get; private set; } = [];
	public MapProp[] DetailProps { get; private set; } = [];

	/// <summary>
	/// Reads the <c>sprp</c> and <c>dprp</c> game lumps. Every Bloodlines map uses static props version 4:
	/// <c>origin, angles, u16 propType, u16 firstLeaf, u16 leafCount, u8 solid, u8 flags, i32 skin, f32 fadeMin, fadeMax,
	/// lightingOrigin</c>, 56 bytes. Game lump offsets are absolute from the start of the BSP.
	/// </summary>
	internal void ReadGameLumps( Stream stream, long fileStart, (int offset, int length, int version) lump )
	{
		if ( lump.length == 0 )
			return;
		var data = ReadRaw( stream, fileStart, lump );
		ValidateRange( 0, 4, data.Length, "Game lump count" );
		var count = BitConverter.ToInt32( data, 0 );
		ValidateRange( 4, (long)count * 16, data.Length, "Game lump directory" );
		for ( var i = 0; i < count; i++ )
		{
			var entry = 4 + i * 16;
			var id = BitConverter.ToInt32( data, entry );
			if ( id is not (StaticPropLump or DetailPropLump) )
				continue;
			var flags = BitConverter.ToUInt16( data, entry + 4 );
			var version = BitConverter.ToUInt16( data, entry + 6 );
			var offset = (long)BitConverter.ToInt32( data, entry + 8 ) - lump.offset;
			var length = BitConverter.ToInt32( data, entry + 12 );
			if ( flags != 0 )
				throw new NotSupportedException( $"Unsupported compressed BSP game lump {i}." );
			ValidateRange( offset, length, data.Length, "BSP game lump" );
			var payload = data.AsSpan( (int)offset, length );
			if ( id == StaticPropLump )
				StaticProps = ParseStaticProps( payload, version );
			else
				DetailProps = ParseDetailProps( payload, version );
		}
	}

	internal static MapProp[] ParseStaticProps( ReadOnlySpan<byte> data, int version )
	{
		if ( version != 4 )
		{
			Log.Warning( $"BSP static-prop version {version} is not a Bloodlines layout; static props were omitted." );
			return [];
		}

		const int stride = 56;
		var position = 0;
		var modelCount = ReadCount( data, ref position, 128, "Static-prop models" );
		var names = new string[modelCount];
		for ( var i = 0; i < names.Length; i++ )
		{
			var name = data.Slice( position, 128 );
			var terminator = name.IndexOf( (byte)0 );
			if ( terminator <= 0 )
				throw new InvalidDataException( "Static-prop model name is empty or unterminated." );
			names[i] = Encoding.ASCII.GetString( name[..terminator] ).Replace( '\\', '/' );
			position += 128;
		}

		var leafCount = ReadCount( data, ref position, 2, "Static-prop leaf references" );
		var leaves = new ushort[leafCount];
		for ( var i = 0; i < leafCount; i++ )
			leaves[i] = BitConverter.ToUInt16( data.Slice( position + i * 2, 2 ) );
		position += leafCount * 2;
		// ReadCount bounds the records; the Unofficial Patch's compiler pads its game lumps past them.
		var propCount = ReadCount( data, ref position, stride, "Static-prop records" );

		var props = new MapProp[propCount];
		for ( var i = 0; i < props.Length; i++, position += stride )
		{
			var record = data.Slice( position, stride );
			var modelIndex = BitConverter.ToUInt16( record[24..] );
			ValidateRange( modelIndex, 1, names.Length, "Static-prop model index" );
			var firstLeaf = BitConverter.ToUInt16( record[26..] );
			var propLeaves = BitConverter.ToUInt16( record[28..] );
			ValidateRange( firstLeaf, propLeaves, leafCount, "Static-prop leaf range" );
			var origin = ReadVector( record );
			var angles = ReadVector( record[12..] );
			var skin = BitConverter.ToInt32( record[32..] );
			props[i] = new MapProp( names[modelIndex], $"prop_static_{i}", origin, new Angles( angles.x, angles.y, angles.z ),
				Math.Max( skin, 0 ), record[30], record[31], leaves.AsSpan( firstLeaf, propLeaves ).ToArray(), BitConverter.ToSingle( record[40..] ) );
		}

		return props;
	}

	/// <summary>
	/// Reads the client-only <c>dprp</c> game lump: version 2 on every map, a model dictionary and 40-byte detail
	/// objects that are all models. Detail objects have no collision. Bytes 28-31 hold the light vrad baked at the
	/// object's origin (<c>ColorRGBExp32</c>), 32-35 four light styles (all 255 on shipped maps): the engine lights
	/// detail objects from that instead of the scene's lights.
	/// </summary>
	internal static MapProp[] ParseDetailProps( ReadOnlySpan<byte> data, int version )
	{
		if ( version != 2 )
		{
			Log.Warning( $"BSP detail-prop version {version} is not a Bloodlines layout; detail props were omitted." );
			return [];
		}

		var position = 0;
		var modelCount = ReadCount( data, ref position, 128, "Detail-prop models" );
		var names = new string[modelCount];
		for ( var i = 0; i < names.Length; i++, position += 128 )
		{
			var name = data.Slice( position, 128 );
			var terminator = name.IndexOf( (byte)0 );
			names[i] = Encoding.ASCII.GetString( terminator < 0 ? name : name[..terminator] ).Replace( '\\', '/' );
		}

		const int stride = 40;
		var count = ReadCount( data, ref position, stride, "Detail-prop records" );
		var props = new MapProp[count];
		for ( var i = 0; i < count; i++, position += stride )
		{
			var record = data.Slice( position, stride );
			var model = BitConverter.ToUInt16( record[24..] );
			ValidateRange( model, 1, names.Length, "Detail-prop model index" );
			var angles = ReadVector( record[12..] );
			props[i] = new MapProp( names[model], $"detail_{i}", ReadVector( record ), new Angles( angles.x, angles.y, angles.z ), 0, 0,
				Leaves: [BitConverter.ToUInt16( record[26..] )],
				Lighting: new Vector3( record[28], record[29], record[30] ) * MathF.Pow( 2, (sbyte)record[31] ) / 255f );
		}

		return props;
	}

	internal static int ReadCount( ReadOnlySpan<byte> data, ref int position, int size, string name )
	{
		ValidateRange( position, 4, data.Length, name );
		var count = BitConverter.ToInt32( data.Slice( position, 4 ) );
		position += 4;
		if ( count < 0 )
			throw new InvalidDataException( $"{name} count is negative." );
		ValidateRange( position, (long)count * size, data.Length, name );
		return count;
	}

	private static Vector3 ReadVector( ReadOnlySpan<byte> data )
	{
		var value = new Vector3( BitConverter.ToSingle( data ), BitConverter.ToSingle( data[4..] ), BitConverter.ToSingle( data[8..] ) );
		if ( !IsFinite( value ) )
			throw new InvalidDataException( "BSP prop has a non-finite transform." );
		return value;
	}
}
