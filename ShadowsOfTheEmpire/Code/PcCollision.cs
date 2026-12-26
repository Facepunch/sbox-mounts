using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShadowsOfTheEmpire;

// One scene build only. Native physics owns the cooked indices. Never retain
// raw level data, triangle keys or Surface references across scene unloads.
internal sealed class PcCollision( LevelData level, float units )
{
	// A triangle can have different first corners or winding in the visibility
	// and collision lists. Compare unscaled PC coordinates without a tolerance.
	readonly record struct Point( float X, float Y, float Z )
	{
		internal Point( Vector3 v ) : this( v.x, v.y, v.z ) { }
		internal bool After( Point p ) => X != p.X ? X > p.X : Y != p.Y ? Y > p.Y : Z > p.Z;
	}

	readonly record struct Triangle( Point A, Point B, Point C )
	{
		internal static Triangle Key( Vector3 a, Vector3 b, Vector3 c )
		{
			var x = new Point( a );
			var y = new Point( b );
			var z = new Point( c );
			if ( x.After( y ) ) (x, y) = (y, x);
			if ( y.After( z ) ) (y, z) = (z, y);
			if ( x.After( y ) ) (x, y) = (y, x);
			return new( x, y, z );
		}
	}

	readonly Dictionary<Triangle, int> visible = new();
	readonly List<Vector3> positions = new();
	readonly List<uint> indices = new();
	readonly List<byte> materials = new();
	readonly List<Surface> surfaces = new();
	readonly Dictionary<string, byte> slots = new();
	internal bool Empty => indices.Count == 0;

	internal void IndexWorld( IEnumerable<int> records ) =>
		IndexParts( records.Select( id => new LevelData.Part( id, LevelData.Basis.Identity ) ) );

	// DATA08 sectors reuse local meshes at different placements. Key the
	// displayed and solid triangles in the same unscaled model space.
	internal void IndexParts( IEnumerable<LevelData.Part> parts )
	{
		LevelData.Basis matrix = default;
		int picture = -1;
		void Remember( Vector3 a, Vector3 b, Vector3 c )
		{
			var key = Triangle.Key( matrix.Apply( a ), matrix.Apply( b ), matrix.Apply( c ) );
			if ( !visible.TryAdd( key, picture ) && visible[key] != picture )
				visible[key] = -1;
		}
		void Index( LevelData.Face face )
		{
			Remember( face.A, face.B, face.C );
			if ( face.Corners == 4 ) Remember( face.A, face.C, face.D );
		}
		Action<LevelData.Face> visit = Index;
		foreach ( var (record, placement) in parts )
		{
			matrix = placement;
			picture = level.Picture( record );
			level.ReadFaces( record, visit );
		}
	}

	byte Slot( string name )
	{
		if ( slots.TryGetValue( name, out var slot ) ) return slot;
		slot = checked((byte)surfaces.Count);
		surfaces.Add( Surface.FindByName( name ) ?? Surface.FindByName( "default" ) );
		slots.Add( name, slot );
		return slot;
	}

	internal void AddWorld( int record, bool floor ) => Add( record, floor, LevelData.Basis.Identity, true );

	// Moving parts are local to their control. Matching their coordinates to
	// the static world would transfer unrelated materials to invisible relays.
	internal void AddPart( LevelData.Part part, bool floor = false ) => Add( part.Record, floor, part.Matrix, false );

	internal void AddSector( LevelData.Part part ) => Add( part.Record, false, part.Matrix, true );

	internal void AddGroundTriangle( Vector3 a, Vector3 b, Vector3 c )
	{
		uint i = (uint)positions.Count;
		positions.Add( a * units );
		positions.Add( b * units );
		positions.Add( c * units );
		indices.Add( i );
		indices.Add( i + 1 );
		indices.Add( i + 2 );
		materials.Add( Slot( PcSurfaces.Name( -1, true ) ) );
	}

	void Add( int record, bool floor, LevelData.Basis transform, bool matchVisible )
	{
		int picture = level.Picture( record );

		void Emit( uint i, uint j, uint k, Vector3 a, Vector3 b, Vector3 c )
		{
			int id = picture;
			if ( matchVisible && visible.TryGetValue( Triangle.Key( a, b, c ), out int match ) )
				id = id < 0 || id == match ? match : -1;
			indices.Add( i );
			indices.Add( j );
			indices.Add( k );
			materials.Add( Slot( PcSurfaces.Name( id, floor ) ) );
		}
		level.ReadFaces( record, face =>
		{
			uint i = (uint)positions.Count;
			var a = transform.Apply( face.A );
			positions.Add( a * units );
			var b = transform.Apply( face.B );
			positions.Add( b * units );
			var c = transform.Apply( face.C );
			positions.Add( c * units );
			Emit( i, i + 1, i + 2, a, b, c );
			if ( face.Corners != 4 ) return;
			var d = transform.Apply( face.D );
			positions.Add( d * units );
			Emit( i, i + 2, i + 3, a, c, d );
		} );
	}

	// Keep the campaign winding. The menu hull also accepts traces from
	// behind thin panels. Reuse the build buffers and preserve each surface.
	internal (PhysicsGroupDescription Original, PhysicsGroupDescription TwoSided) BuildPair( string path, string menuPath )
	{
		var original = Cook( path );
		int count = indices.Count;
		for ( int i = 0; i < count; i += 3 )
		{
			indices.Add( indices[i] );
			indices.Add( indices[i+2] );
			indices.Add( indices[i+1] );
			materials.Add( materials[i/3] );
		}
		return (original, Build( menuPath ));
	}

	PhysicsGroupDescription Cook( string path )
	{
		if ( Empty ) throw new InvalidDataException( "Empty PC collision mesh" );
		var body = new PhysicsBodyBuilder().AddMesh( positions.ToArray(), indices.ToArray(), materials.ToArray() );
		return PhysicsGroupDescription.Create( path, [body], surfaces );
	}

	internal PhysicsGroupDescription Build( string path )
	{
		var physics = Cook( path );
		positions.Clear();
		indices.Clear();
		materials.Clear();
		return physics;
	}
}
