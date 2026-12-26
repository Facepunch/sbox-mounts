using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// DATA04 has five twelve-slot Expl groups. The projectile bank shares
	// the impact group with the combat scene and the same Misl mesh across shots.
	internal Model[][] ReadEffects( PcMeshes meshes, string name )
	{
		var group = ReadGroups().Find( x => x.Type == 0x4578706c );
		Require( group.Stride == 300 && group.Count == 60 );
		var result = new Model[5][];
		for ( int family = 1; family < 5; family++ )
		{
			int p = objectOrigin + group.Offset + family * 12 * group.Stride;
			int count = Big( p + 216 );
			Require( count == (family == 3 ? 3 : 6) );
			var root = ReadRoot( Big( p + 140 ), default );
			var parts = ModelGeometry( root ).Select( r => new Part( r, Basis.Identity ) ).ToArray();
			Require( parts.Length > 0 );
			var frames = result[family] = new Model[count];
			for ( int i = 0; i < count; i++ )
			{
				int reference = Big( p + 152 + i * 4 );
				Require( reference >> 24 == 8 );
				int descriptor = Pointer( header + 48 ) + 16 * (reference & 0xffffff);
				Require( descriptor <= Pointer( header + 20 ) - 16 );
				int picture = Word( descriptor + 8 );
				frames[i] = meshes.BuildEffect( $"{name}/effect{family}_{i}", parts, picture );
			}
		}
		return result;
	}

	internal Model ReadSeeker( PcMeshes meshes, string name )
	{
		var group = ReadGroups().Find( x => x.Type == 0x4d69736c );
		Require( group.Stride == 172 && group.Count == 20 );
		var root = ReadRoot( Big( objectOrigin + group.Offset + 136 ), default );
		var pose = ReadPose( new Troop( 0, group.Offset, -1, default, root, root.Node ) );
		Require( pose.Parts.Count == 3 && pose.Parts.All( part => part.Matrix.X.Length == .125f ) );
		return meshes.BuildEffect( name, pose.Parts );
	}
}
