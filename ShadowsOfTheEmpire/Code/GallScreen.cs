using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// 47C21E takes the selector from tag 21 and updates only the tag 22 material.
	internal int GallScreen( Region region, PcMeshes meshes, GameObject world, string name )
	{
		int material = region.Value( 22 );
		Require( material >> 24 == 7 );
		int address = Pointer( header + 44 ) + (material & 0xffffff) * 12;
		int id = GeometryFor( region, 9 ).Single( i => Pointer( Record( i ) + 36 ) == address );
		int list = Payload( region.Value( 21 ), 16 ) - 4;
		int count = 0;
		while ( count < 4 && Big( list + count * 4 ) != 0 ) count++;
		Require( count is 2 or 4 && Big( list + count * 4 ) == 0 );
		var models = new Model[count];
		for ( int i = 0; i < count; i++ )
		{
			int selector = Big( list + 4 * i );
			Require( selector >> 24 == 8 );
			int descriptor = Pointer( header + 48 ) + (selector & 0xffffff) * 16;
			Require( descriptor < Pointer( header + 20 ) );
			models[i] = meshes.BuildModel( $"{name}/screen{region.Id}_{i}",
				new[] { new Part( id, Basis.Identity ) }, Word( descriptor + 8 ) );
		}
		var obj = new GameObject( true, $"Gall screen {region.Id}" ) { Parent = world };
		obj.AddComponent<ModelRenderer>().Model = models[^1];
		var screen = obj.AddComponent<GallScreen>();
		screen.Region = region.Id;
		screen.Frames = models;
		return id;
	}
}

public sealed class GallScreen : Component
{
	[Property] public int Region { get; set; }
	[Property] public Model[] Frames { get; set; }
}
