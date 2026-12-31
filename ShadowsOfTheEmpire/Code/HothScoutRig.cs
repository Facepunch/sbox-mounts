using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record ScoutAssets( Rig Body, Model Head, HothScoutBinding[] Shields );

	internal ScoutAssets BuildScouts( PcMeshes meshes )
	{
		const string name = "sote/hoth/scout";
		var shields = ReadHothScouts();
		var scouts = ReadGroups().Find( group => group.Type == (int)HothUnit.Scout );
		int record = scouts.Offset;
		ModelRoot Node( int offset ) => ReadRoot( Big( objectOrigin + record + offset ), default );
		int Child( int p ) => Pointer( Pointer( p + 16 ) );
		void Scale( int node, float xy )
		{
			Require( NodeInfo( node ) == (24, 1) && Position( node + 20 ) == Vector3.Forward * xy &&
				Position( node + 32 ) == Vector3.Left * xy && Position( node + 44 ) == Vector3.Up * 2.5f &&
				Position( node + 56 ) == Vector3.Zero );
		}
		var root = Node( 236 );
		var pose = Node( 256 );
		int scale = Child( Child( root.Node ) );
		Scale( scale, 2.5f );
		Require( Child( scale ) == pose.Node && Node( 240 ).Node == pose.Node + 12 * 72 &&
			Node( 244 ).Node == pose.Node + 72 );
		var actor = new Troop( -1, record, 0, default, root, pose.Node );
		var motions = Chains( -1, record, 276 ).ToArray();
		var body = DecodeRig( actor, null, meshes, name, -1, motions, 1, 2.5f, true );
		Require( body.Bones[12].Parent == 1 && body.Bones[1].Parent == 0 );

		// 40C495 composes the neck from the first, second and last joints.
		// The separately aimed head has its own reversed X/Y basis.
		int head = Child( Node( 248 ).Node );
		Scale( head, -2.5f );
		int selector = Child( head );
		Require( NodeInfo( selector ) == (32, 2) );
		var parts = DetailParts( Child( selector ) );
		Require( parts.Select( p => p.Record ).SequenceEqual( Enumerable.Range( 457, 10 ) ) );
		return new( body, meshes?.BuildModel( name + "/head", parts ), shields );
	}
}
