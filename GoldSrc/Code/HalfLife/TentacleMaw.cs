using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class TentacleMaw : MapEntity
{
	internal static TentacleMaw Create( HalfLifeMount mount, Entity entity )
	{
		if ( mount.FindMountPath( "models/maw.mdl" ) is not { } file ||
			Model.Load( $"mount://{mount.Ident}/{file}.vmdl" ) is not { IsError: false } model ) return null;

		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		go.WorldRotation = Rotation.From( 90, entity.Angles.yaw, entity.Angles.roll );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		if ( model.AnimationCount > 0 ) renderer.Sequence.Name = model.GetAnimationName( 0 );
		renderer.PlaybackRate = entity.GetFloat( "framerate" );
		MapBuilder.ApplyBody( renderer, entity );
		return go.AddComponent<TentacleMaw>();
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		var hull = new BBox( new Vector3( -32, -32, 0 ), new Vector3( 32, 32, 64 ) );
		var floor = Scene.Trace.Box( hull, WorldPosition, WorldPosition + Vector3.Down * 8192 ).WithTag( "world" ).Run();
		if ( floor.Hit && !floor.StartedSolid ) WorldPosition = floor.EndPosition;
	}
}
