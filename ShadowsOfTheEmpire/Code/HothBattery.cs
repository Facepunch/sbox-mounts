using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal readonly record struct Emplacement( Transform Pose, float Radius, float Height, float Health, bool Generator );
	internal sealed record Battery( Emplacement[] Positions, Model Base, Model Turret );

	internal Battery ReadBattery( PcMeshes meshes )
	{
		var guns = ReadGroups().Find( g => g.Type == 0x7262676e );
		Require( guns.Count == 4 && guns.Stride == 336 );
		var positions = new Emplacement[4];
		int pedestal = 0, turret = 0;
		for ( int i = 0; i < positions.Length; i++ )
		{
			int p = objectOrigin + guns.Offset + i * guns.Stride;
			bool generator = i == 3;
			Require( Big( p + 264 ) == (generator ? 2 : 0) && Big( p + 244 ) == (generator ? 0 : 1) );
			var at = Position( p + 76, true );
			var forward = Position( p + 44, true );
			Require( forward == (generator ? Vector3.Left : Vector3.Right) );
			var size = Position( p + 92, true );
			var health = System.BitConverter.Int32BitsToSingle( Big( p + 260 ) );
			var height = System.BitConverter.Int32BitsToSingle( Big( p + 104 ) );
			Require( size.x == size.y && size.z == 0 && health == 500 &&
				size.x == (generator ? 150 : 12) && height == (generator ? 110 : 30) );
			positions[i] = new( new Transform( at * PcMeshes.Scale, Rotation.FromYaw( generator ? 0 : 180 ) ),
				size.x, height, health, generator );
			// 409AD2 disables both gun nodes on the generator slot.
			if ( generator ) continue;
			int root = ReadRoot( Big( p + 108 ), at ).Node;
			int top = ReadRoot( Big( p + 112 ), at ).Node;
			Require( NodeInfo( root ) == (20, 2) && Pointer( Pointer( root + 16 ) ) == top && NodeInfo( top ) == (20, 1) );
			int a = Pointer( Pointer( root + 16 ) + 4 ), b = Pointer( Pointer( top + 16 ) );
			Require( i == 0 || a == pedestal && b == turret );
			pedestal = a;
			turret = b;
		}
		var body = DetailParts( pedestal );
		var head = DetailParts( turret );
		Require( body.Select( p => p.Record ).SequenceEqual( Enumerable.Range( 515, 4 ) ) &&
			head.Select( p => p.Record ).SequenceEqual( Enumerable.Range( 507, 8 ) ) );
		return new( positions, meshes?.BuildModel( "sote/hoth/base", body ), meshes?.BuildModel( "sote/hoth/turret", head ) );
	}
}
