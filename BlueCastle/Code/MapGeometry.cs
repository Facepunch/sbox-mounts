using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BlueCastle;

// The level and the scene node tables both use metres with Y up, but
// disagree about the order of translation, rotation and scale.
internal readonly record struct Placement( Vector3 Position, Rotation Rotation, Vector3 Scale )
{
	internal const float Inches = 39.37007874f;
	internal static Placement Identity => new( Vector3.Zero, Rotation.Identity, Vector3.One );

	internal static Vector3 Convert( float x, float y, float z ) => new Vector3( z, x, y ) * Inches;

	internal static Placement Read( ReadOnlySpan<byte> bytes, bool node = false )
	{
		float x = BitConverter.ToSingle( bytes );
		float y = BitConverter.ToSingle( bytes[4..] );
		float z = BitConverter.ToSingle( bytes[8..] );
		var scale = new Vector3( z, x, y );
		var pos = bytes[(node ? 12 : 28)..];
		var q = bytes[(node ? 24 : 12)..];
		var r = new Rotation( BitConverter.ToSingle( q[8..] ), BitConverter.ToSingle( q ), BitConverter.ToSingle( q[4..] ), BitConverter.ToSingle( q[12..] ) );
		var point = Convert( BitConverter.ToSingle( pos ), BitConverter.ToSingle( pos[4..] ), BitConverter.ToSingle( pos[8..] ) );
		if ( !float.IsFinite( point.LengthSquared + scale.LengthSquared + (r * Vector3.Up).LengthSquared ) )
			throw new InvalidDataException( "Invalid level transform." );
		return new( point, r.Normal, scale );
	}

	internal Vector3 Transform( Vector3 v ) => Position + Rotation * (Scale * v);
	internal Placement Combine( Placement child ) => new( Transform( child.Position ), Rotation * child.Rotation, Scale * child.Scale );
}

internal sealed record MapGeometry( byte[] Data, List<Draw> Draws, Dictionary<string, Placement> Nodes )
{
	internal static string Name( ReadOnlySpan<byte> field )
	{
		int end = field.IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( end < 0 ? field : field[..end] ).ToLowerInvariant();
	}

	internal static IEnumerable<MapGeometry> Read( byte[] bytes, bool dr3, int depth = 0 )
	{
		if ( depth > 5 ) throw new InvalidDataException( "Too many nested model packages." );
		var scene = BigArchive.Open( bytes );
		if ( scene.ContainsKey( "SceneHeader" ) )
		{
			var draws = ItemMesh.Read( bytes, scene, dr3, scenery: true );
			if ( draws is not null )
				yield return new( bytes, draws, dr3 ? ReadRigid( bytes, scene, draws ) : ReadNodes( bytes, scene, draws ) );
			yield break;
		}

		foreach ( var (name, child) in scene )
		{
			if ( !name.EndsWith( ".big", StringComparison.OrdinalIgnoreCase ) || child.Length < 24 ) continue;
			using var stream = new MemoryStream( bytes, writable: false );
			foreach ( var mesh in Read( child.Read( stream ), dr3, depth + 1 ) ) yield return mesh;
		}
	}

	// A DR3 object can mix body geometry in model space with rigid
	// parts (wheels, doors, etc.) stored relative to a skeleton joint.
	// Only the latter have the local-space flag in the shape descriptor.
	static Dictionary<string, Placement> ReadRigid( byte[] data, Dictionary<string, Entry> scene, List<Draw> draws )
	{
		if ( !scene.TryGetValue( "_ANIMLIB_SKELETON_", out var record ) || record.Length < 16 ) return null;
		var rig = record.View( data );
		int count = BitConverter.ToInt32( rig[4..] );
		if ( count is < 2 or > 255 || 16 + 37 * count > rig.Length ) return null;
		var world = new Placement[count];
		for ( int i = 0; i < count; i++ )
		{
			var node = rig[(16 + i * 36)..];
			var rotation = new Rotation( BitConverter.ToSingle( node[8..] ), BitConverter.ToSingle( node ),
				BitConverter.ToSingle( node[4..] ), BitConverter.ToSingle( node[12..] ) );
			var point = Placement.Convert( BitConverter.ToSingle( node[16..] ), BitConverter.ToSingle( node[20..] ), BitConverter.ToSingle( node[24..] ) );
			int parent = rig[16 + 36 * count + i];
			var local = new Placement( point, rotation.Normal, Vector3.One );
			world[i] = parent < i ? world[parent].Combine( local ) : local;
		}

		var rigid = new Dictionary<string, Placement>();
		foreach ( var draw in draws )
		{
			if ( !scene.TryGetValue( draw.Shape + " desc2", out var entry ) || entry.Length < 32 ) continue;
			var header = entry.View( data );
			int joint = BitConverter.ToInt32( header[4..] );
			if ( joint >= 0 && joint < count && BitConverter.ToInt32( header[28..] ) == 1 )
				rigid[draw.Shape] = world[joint];
		}
		return rigid;
	}

	static Dictionary<string, Placement> ReadNodes( byte[] data, Dictionary<string, Entry> scene, List<Draw> draws )
	{
		if ( !scene.TryGetValue( "SceneDescription", out var table ) ) return null;
		var description = table.View( data );
		var nodes = new Dictionary<int, (int Parent, Placement Transform)>();
		for ( int i = 0; i <= description.Length - 36; i += 36 )
		{
			if ( BitConverter.ToInt32( description[(i + 32)..] ) != 2 ) continue;
			var name = Name( description.Slice( i, 32 ) );
			if ( !scene.TryGetValue( name, out var entry ) || entry.Length != 52 )
				entry = scene.FirstOrDefault( x => x.Value.Length == 52 && x.Key.StartsWith( name, StringComparison.OrdinalIgnoreCase ) ).Value;
			if ( entry.Length != 52 ) continue;
			var record = entry.View( data );
			nodes[BitConverter.ToInt32( record )] = (BitConverter.ToInt32( record[4..] ), Placement.Read( record[12..], node: true ));
		}

		if ( nodes.Count == 0 ) return null;
		var headers = scene.TryGetValue( "persistent.big", out var persistent ) ? BigArchive.Open( data, persistent ) : scene;
		var transforms = new Dictionary<string, Placement>();
		foreach ( var shape in draws.Select( d => d.Shape ).Distinct() )
		{
			if ( !headers.TryGetValue( shape, out var header ) || header.Length < 8 ) continue;
			int node = BitConverter.ToInt32( header.View( data )[4..] );
			var transform = Placement.Identity;
			int depth = 0;
			while ( nodes.TryGetValue( node, out var local ) )
			{
				if ( ++depth > 256 ) throw new InvalidDataException( "Invalid scene hierarchy." );
				transform = local.Transform.Combine( transform );
				if ( local.Parent == node ) break;
				node = local.Parent;
			}
			transforms[shape] = transform;
		}
		return transforms;
	}
}
