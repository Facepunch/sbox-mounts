using Sandbox.Animation;

namespace Quake;

partial class MapBuilder
{
	private void AddGasFlame( GameObject world, BSP.Entity entity )
	{
		var path = Host.AssetPath( PakDir, "progs/flame3.mdl", "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var material = Material.Load( $"{path}/translucent.vmat" );
		if ( material is not { IsError: false } ) return;
		AddLayer( "small", 0.6f, entity.Rotation );
		AddLayer( "large", 0.4f, Rotation.Identity );

		void AddLayer( string sequence, float alpha, Rotation rotation )
		{
			var go = new GameObject( world, true, entity.TypeName ) { WorldPosition = entity.Position, WorldRotation = rotation };
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.MaterialOverride = material;
			renderer.Tint = Color.White.WithAlpha( alpha );
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = Graph.Load( $"{path}/{sequence}.loop.ag" );
		}
	}
}
