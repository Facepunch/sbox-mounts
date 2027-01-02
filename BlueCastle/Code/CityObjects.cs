using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BlueCastle;

// District objects can reference either a model directly or an object
// definition whose dynamic prop component points to an item definition.
internal sealed class CityObjects
{
	internal readonly record struct Source( string Name, string File, Entry Model, Entry Texture, string High = null )
	{
		internal (byte[] Data, MapTextures Textures) Load( Func<string, Stream> open )
		{
			using var input = open( File );
			var bytes = Model.Read( input );
			var images = new MapTextures();
			images.AddEmbedded( bytes );
			if ( Texture.Length > 0 ) images.Add( Texture.Read( input ) );
			if ( High is not null )
			{
				using var stream = open( High );
				if ( stream is not null && stream.Length is >= 24 and <= 67108864 )
				{
					var high = new byte[(int)stream.Length];
					stream.ReadExactly( high );
					images.Add( high );
				}
			}
			return (bytes, images);
		}
	}
	internal readonly record struct Instance( Source Source, Placement Pose, bool Door );
	internal readonly List<Instance> Objects = new();

	internal readonly record struct Cell( int X, int Y )
	{
		const float Size = 25 * Placement.Inches;
		internal static Cell From( Vector3 p ) => new( (int)MathF.Floor( p.x / Size ), (int)MathF.Floor( p.y / Size ) );
		internal float Distance( Vector3 point )
		{
			var center = new Vector3( (X + 0.5f) * Size, (Y + 0.5f) * Size, point.z );
			return (center - point).Length - Size * 0.71f;
		}
	}

	// Districts share some placements at their boundaries, especially
	// South Almuda and the freeway. Different ids can describe the
	// same model, transform and collision, so emit just one instance.
	internal Dictionary<Cell, List<Instance>> Districts() => Objects.Distinct()
		.GroupBy( item => Cell.From( item.Pose.Position ) )
		.ToDictionary( cell => cell.Key, cell => cell.ToList() );

	readonly Dictionary<string, Source> models = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<uint, Source> assets = new();
	readonly Dictionary<uint, uint[]> states = new();
	readonly Dictionary<uint, uint> components = new();
	readonly Dictionary<uint, string> items = new();
	readonly HashSet<(uint Id, uint Asset, Vector3 Position)> seen = new();

	static uint Id( string text )
	{
		uint id = 0;
		foreach ( char c in text ) id = unchecked(id * 65599 + c);
		return id;
	}

	internal static IEnumerable<string> Definitions()
	{
		for ( int i = 0; i < 4; ++i ) yield return $"data/gameplay/coregameplay_bulk{i}.bin";
		for ( int i = 1; i <= 4; ++i ) yield return $"dlc/dlc_episode{i}.bin";
		yield return "dlc/dlc_preorder.bin";
		yield return "data/gameplay/coregameplay_sgraph.bin";
		yield return "data/collectibles/collectibles.bin";
		yield return "data/gameplay/effects.bin";
		yield return "data/mission/fs_scriptmission.bin";
		yield return "data/mission/fs_cinematics.bin";
		yield return "data/levels/san_paulino.bin";
		for ( int i = 1; i <= 4; ++i ) yield return $"dlc/dlc_episode{i}_scriptmission.bin";
	}

	internal CityObjects( Func<string, Stream> open, IEnumerable<string> levels, IEnumerable<string> additional )
	{
		foreach ( string file in new[] { "data/launchstreamedassets.big", BigArchive.Filename } )
		{
			using var stream = open( file );
			if ( stream is null ) continue;
			var entries = BigArchive.Open( stream );
			foreach ( var (key, entry) in entries )
			{
				if ( !key.EndsWith( ".big" ) ) continue;
				string name = key[..^4].ToLowerInvariant();
				entries.TryGetValue( $"lodtex_{name}.hrt", out var high );
				var source = new Source( name, file, entry, high );
				models[name] = source;
				assets[Id( name )] = source;
				assets[Id( name.Replace( "_", "" ) )] = source;
			}
		}

		// Episode assets can live in standalone BIGs. The containing file
		// includes the preview texture and the high mips are in a sibling HRT.
		foreach ( var file in additional )
		{
			string name = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
			if ( models.ContainsKey( name ) ) continue;
			using var stream = open( file );
			if ( stream is null || stream.Length is < 24 or > 67108864 ) continue;
			int length = (int)stream.Length;
			models[name] = new( name, file, new Entry( 0, length, length, false ), default, file[..^4] + ".hrt" );
		}

		foreach ( var file in Definitions() )
		{
			using var stream = open( file );
			if ( stream is not null ) ReadLinks( Read( stream ) );
		}
		foreach ( var (key, links) in states )
		{
			foreach ( var link in links )
			{
				if ( !components.TryGetValue( link, out var item ) || !items.TryGetValue( item, out var name ) ) continue;
				if ( models.TryGetValue( name, out var source ) ) assets[key] = source;
			}
		}

		foreach ( var level in levels )
		{
			using var stream = open( level );
			if ( stream is not null ) ReadDistrict( Read( stream ) );
		}
	}

	static byte[] Read( Stream stream )
	{
		if ( stream.Length is < 8 or > 16777216 ) throw new InvalidDataException( "Invalid district data size." );
		var bytes = new byte[(int)stream.Length];
		stream.ReadExactly( bytes );
		if ( Encoding.ASCII.GetString( bytes, 4, 4 ) != "v002" ) throw new InvalidDataException( "Unknown level version." );
		return bytes;
	}

	// Each field starts on a bit boundary. Iterate all eight alignments,
	// then require the serialized Key to agree with the record header.
	static void Align( byte[] data, byte[] aligned, int shift )
	{
		for ( int i = 0; i < data.Length - 1; ++i )
			aligned[i] = (byte)((data[i] >> shift) | (data[i + 1] << (8 - shift)));
		aligned[^1] = (byte)(data[^1] >> shift);
	}

	static uint Bits( byte[] data, int at, int count )
	{
		if ( at < 0 || at + count > data.Length * 8 ) return 0;
		ulong value = 0;
		int start = at >> 3;
		for ( int i = 0; i * 8 < count + (at & 7); i++ )
			value |= (ulong)data[start + i] << (8 * i);
		return (uint)((value >> (at & 7)) & ((1UL << count) - 1));
	}

	static int Count( byte[] data, ref int at )
	{
		int width = (int)Bits( data, at, 5 );
		int count = (int)Bits( data, at + 5, width );
		at += 5 + width;
		return count;
	}

	void ReadLinks( byte[] data )
	{
		uint obj = Id( "cGameObjectState" ), prop = Id( "cDynamicPropComponentState" );
		var bytes = new byte[data.Length];
		var paths = new List<(int At, string Model)>();
		var definitions = new List<(int At, uint Id)>();
		for ( int shift = 0; shift < 8; ++shift )
		{
			Align( data, bytes, shift );
			for ( int i = 0; i <= bytes.Length - 8; ++i )
			{
				uint type = BitConverter.ToUInt32( bytes, i );
				uint key = BitConverter.ToUInt32( bytes, i + 4 );
				int at = i * 8 + shift;
				if ( type == prop ) components[key] = Bits( data, at + 64, 32 );
				else if ( type == obj && key != 0 && Bits( data, at + 216, 32 ) == key )
				{
					int cursor = at + 248;
					int count = Count( data, ref cursor );
					if ( count > 160 ) continue;
					cursor += count * 32;
					if ( Count( data, ref cursor ) != count || cursor + 32 * count > data.Length * 8 ) continue;
					var links = new uint[count];
					for ( int j = 0; j < count; ++j ) links[j] = Bits( data, cursor + j * 32, 32 );
					states[key] = links;
				}
				else if ( type == key && key != 0 && key != uint.MaxValue ) definitions.Add( (at, key) );
				else if ( (type | 0x20202020) == 0x61746164 && bytes[i + 4] is 47 or 92 )
				{
					// Paths have a variable-width length immediately before "data/".
					for ( int width = 8; width >= 3; --width )
					{
						if ( Bits( data, at - 5 - width, 5 ) != width ) continue;
						int length = (int)Bits( data, at - width, width );
						if ( length < (1 << (width - 1)) || length > 145 || i + length > bytes.Length ) continue;
						string path = Encoding.ASCII.GetString( bytes, i, length ).Replace( '\\', '/' ).ToLowerInvariant();
						if ( !path.Contains( "/models/" ) && !path.Contains( "/dynamicprops" ) ) continue;
						var name = path[(path.LastIndexOf( '/' ) + 1)..];
						if ( name.EndsWith( ".big" ) ) name = name[..^4];
						paths.Add( (at, name) );
						break;
					}
				}
			}
		}

		paths.Sort();
		definitions.Sort();
		int first = 0;
		foreach ( var (offset, id) in definitions )
		{
			while ( first < paths.Count && paths[first].At < offset + 64 ) ++first;
			if ( first == paths.Count ) break;
			if ( paths[first].At - offset < 688 && models.ContainsKey( paths[first].Model ) )
				items[id] = paths[first].Model;
		}
	}

	void ReadDistrict( byte[] data )
	{
		string[] classes = ["Level", "Door", "Vehicle", "Dispenser", "CustomTexture", "Collectible", "SavePoint"];
		var types = classes.Select( name => Id( $"c{name}Placement" ) ).ToHashSet();
		uint door = Id( "cDoorPlacement" );
		var bytes = new byte[data.Length];
		for ( int shift = 0; shift < 8; ++shift )
		{
			Align( data, bytes, shift );
			for ( int i = 0; i <= bytes.Length - 36; ++i )
			{
				uint type = BitConverter.ToUInt32( bytes, i );
				if ( !types.Contains( type ) ) continue;
				uint id = BitConverter.ToUInt32( bytes, i + 4 );
				uint asset = BitConverter.ToUInt32( bytes, i + 8 );
				int packed = (i + 24) * 8;
				if ( Bits( bytes, packed + 57, 32 ) != id || !assets.TryGetValue( asset, out var model ) ) continue;

				// Three 7-bit scale indices, then a 9-bit value per quaternion component.
				const uint unit = 9 | (9 << 7) | (9 << 14);
				if ( Bits( bytes, packed, 21 ) != unit ) continue;
				float Q( int j ) => Bits( bytes, packed + 21 + 9 * j, 9 ) / 255.5f - 1;
				float x = Q( 0 ), y = Q( 1 ), z = Q( 2 ), w = Q( 3 );
				if ( x * x + y * y + z * z + w * w is < 0.98f or > 1.021f ) continue;
				var rotation = new Rotation( z, x, y, w );
				var position = Placement.Convert( BitConverter.ToSingle( bytes, i + 12 ), BitConverter.ToSingle( bytes, i + 16 ), BitConverter.ToSingle( bytes, i + 20 ) );
				if ( !float.IsFinite( position.LengthSquared ) || !seen.Add( (id, asset, position) ) ) continue;
				// District records also refer to the distance model of some
				// wrecks. At prop streaming distances use the full vehicle.
				if ( model.Name.EndsWith( "_lod" ) && models.TryGetValue( model.Name[..^4], out var full ) ) model = full;
				Objects.Add( new( model, new( position, rotation.Normal, Vector3.One ), type == door ) );
			}
		}
	}
}
