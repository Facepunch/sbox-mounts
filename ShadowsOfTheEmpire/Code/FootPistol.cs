using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Humn +388 is the animated hierarchy. The firing reference at +580
	// has no mesh. The hand and the grip share a picture, so filter by node.
	internal Model BuildFootPistol( PcMeshes meshes, string name, out Vector3 muzzle )
	{
		var human = ReadGroups().Find( g => g.Type == 0x48756d6e );
		Require( human.Count == 1 && human.Stride > 584 );
		int p = objectOrigin + human.Offset;
		var root = ReadRoot( Big( p + 584 ), default );
		int skeleton = ReadRoot( Big( p + 388 ), default ).Node;
		int joint = ReadRoot( Big( p + 388 ) + 12, default ).Node;
		var pose = ReadPose( new Troop( 0, human.Offset, -1, default, root, skeleton ) );
		Require( NodeInfo( joint ) == (20, 2) );
		int list = Pointer( joint + 16 );
		int hand = Pointer( list );
		int pistol = Pointer( list + 4 );
		Require( NodeInfo( hand ) == (36, 1) && NodeInfo( pistol ) == (36, 2) );
		int records = Pointer( pistol + 16 );
		int Index( int entry, int picture )
		{
			int record = Pointer( entry );
			int id = (record - geometry) / 44;
			Require( Record( id ) == record && Picture( id ) == picture );
			return id;
		}
		int fingers = Index( Pointer( hand + 16 ), 223 );
		int barrel = Index( records, 102 );
		int grip = Index( records + 4, 223 );
		Require( fingers != grip );
		var barrelPart = pose.Parts.Find( x => x.Record == barrel );
		Require( barrelPart.Joint == 12 && pose.Parts.Exists( x => x.Record == grip && x.Joint == 12 ) );
		float scale = barrelPart.Matrix.X.Length;
		Require( scale > 0 && MathF.Abs( scale - barrelPart.Matrix.Y.Length ) < 0.0001f &&
			MathF.Abs( scale - barrelPart.Matrix.Z.Length ) < 0.0001f );
		// Rebase around the grip center, with PC -X along the bore and -Y up.
		var basis = new Basis( -Vector3.Forward * scale, -Vector3.Up * scale, -Vector3.Left * scale, default );
		Vector3 center = (Position( Record( grip ) ) + Position( Record( grip ) + 12 )) * 0.5f;
		basis = basis with { Origin = -basis.Apply( center ) };
		// Only the standalone pistol gets the first-person geometry corrections.
		var rim = new System.Collections.Generic.HashSet<Vector3>();
		float plane = Position( Record( barrel ) ).x;
		void ReadWeapon( int record, Polygon emit )
		{
			if ( record == barrel ) ReadReceiver( barrel, ( a,b,c,d,n,f ) =>
			{
				if ( a.Position.x == plane ) rim.Add( a.Position );
				if ( b.Position.x == plane ) rim.Add( b.Position );
				if ( c.Position.x == plane ) rim.Add( c.Position );
				if ( n == 4 && d.Position.x == plane ) rim.Add( d.Position );
				emit( a,b,c,d,n,f );
			} );
			else ReadGrip( grip, Position( Record( barrel ) + 12 ), emit );
		}
		var model = meshes.BuildModel( name, [new Part( barrel, basis ), new Part( grip, basis )], readFaces: ReadWeapon, collisionMass: 1f );
		Require( rim.Count == 4 );
		var tip = Vector3.Zero;
		foreach ( var point in rim ) tip += point;
		muzzle = basis.Apply( tip / rim.Count ) * PcMeshes.Scale;
		return model;
	}

	// The sight's rear plane is open. Its two side faces and roof already
	// contain all four corners with UVs, colors and the correct seam.
	void ReadReceiver( int record, Polygon emit )
	{
		SurfacePoint lo = default, hi = default, left = default, right = default;
		int face = 0;
		ReadPolygons( record, ( a, b, c, d, count, parameter ) =>
		{
			emit( a, b, c, d, count, parameter );
			if ( face == 4 ) { lo = b; left = c; }
			if ( face == 36 ) { hi = a; right = d; }
			face++;
		} );
		Require( face == 40 && lo.Position.x == hi.Position.x && left.Position.x == right.Position.x &&
			lo.Position.x == left.Position.x && lo.Position.z < hi.Position.z && left.Position.y < lo.Position.y &&
			left.Position.z == lo.Position.z && right.Position.z == hi.Position.z );
		emit( hi, right, left, lo, 4, 0 );
	}

	// The source sides join diagonally across the handle. Pair corresponding
	// ends of the two rings and seat the rear edge flush under the receiver.
	void ReadGrip( int record, Vector3 rear, Polygon emit )
	{
		var ring = new SurfacePoint[8];
		int face = 0;
		ReadPolygons( record, ( a, b, c, d, count, parameter ) =>
		{
			Require( count == 4 && face <= 4 );
			if ( face == 0 ) { ring[0] = a; ring[1] = b; ring[2] = c; ring[3] = d; }
			else ring[face + 3] = b;
			face++;
		} );
		Require( face == 5 && ring[4].Position.z > ring[5].Position.z &&
			ring[4].Position.x > ring[7].Position.x && ring[0].Position.x > rear.x );
		for ( int i = 4; i < 6; i++ )
			ring[i] = ring[i] with { Position = new Vector3( rear.x, rear.y, ring[i].Position.z ) };
		emit( ring[0], ring[1], ring[2], ring[3], 4, 0 );
		for ( int i = 0; i < 4; i++ )
			emit( ring[i], ring[4 + (i + 1) % 4], ring[4 + i], ring[(i + 3) % 4], 4, 0 );
	}
}
