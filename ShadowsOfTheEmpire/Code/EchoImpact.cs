using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal Model[] BuildImpacts( PcMeshes meshes, string name )
		=> ExplosionFrames( meshes, name, 60, 8, 1033 );

	internal Model[] ExplosionFrames( PcMeshes meshes, string name, int count, int frames, int firstPicture, int slot = 0 )
	{
		var group = ReadGroups().Find( x => x.Type == 0x4578706c );
		Require( group.Stride == 300 && group.Count == count );
		int p = objectOrigin + group.Offset + slot * group.Stride;
		Require( Big( p + 216 ) == frames && frames is > 0 and <= 16 );
		int record = ModelGeometry( ReadRoot( Big( p + 140 ), default ) ).Single();
		var models = new Model[frames];
		for ( int i = 0; i < models.Length; i++ )
		{
			int reference = Big( p + 152 + i * 4 );
			Require( reference >> 24 == 8 );
			int descriptor = Pointer( header + 48 ) + 16 * (reference & 0xffffff);
			Require( descriptor <= Pointer( header + 20 ) - 16 );
			int picture = Word( descriptor + 8 );
			Require( picture == firstPicture - i );
			Part[] parts = [new Part( record, Basis.Identity )];
			models[i] = meshes.BuildEffect( $"{name}/impact{i}", parts, picture );
		}
		return models;
	}
}
