using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class CinematicActor : MapEntity
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool RemoveOnFinish { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Play ) )] bool Playing { get; set; }
	TimeUntil _remove;

	internal static CinematicActor Create( HalfLifeMount mount, Entity entity )
	{
		var name = entity.ClassName switch
		{
			"monster_cine_scientist" => "cine-scientist",
			"monster_cine_barney" => "cine-barney",
			"monster_cine_panther" => "cine-panther",
			"monster_cine2_hvyweapons" => "cine2_hvyweapons",
			"monster_cine2_slave" => "cine2_slave",
			"monster_cine2_scientist" => "cine2-scientist",
			"monster_cine3_barney" => "cine3-barney",
			"monster_cine3_scientist" => "cine3-scientist",
			_ => null
		};
		if ( name is null || mount.FindMountPath( $"models/{name}.mdl" ) is not { } file ||
			Model.Load( $"mount://{mount.Ident}/{file}.vmdl" ) is not { IsError: false, AnimationCount: > 0 } model ) return null;

		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var sequence = entity.GetInt( "impulse" );
		renderer.Sequence.Name = model.GetAnimationName( (uint)sequence < model.AnimationCount ? sequence : 0 );
		renderer.PlaybackRate = 0;
		MapBuilder.ApplyBody( renderer, entity );
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Center = Vector3.Up * 32;
		hull.Scale = new Vector3( 32, 32, 64 );
		var actor = go.AddComponent<CinematicActor>();
		actor.Renderer = renderer;
		actor.RemoveOnFinish = entity.SpawnFlags != 0;
		return actor;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( Networking.IsHost && CanTrigger && Renderer.IsValid() && !Playing )
		{
			// Retail checks the finished sequence on the following one-second think,
			// then schedules removal for the think after that.
			_remove = System.MathF.Ceiling( Renderer.Sequence.Duration ) + 2;
			Playing = true;
		}
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	void Play( bool previous, bool current )
	{
		if ( Renderer.IsValid() ) Renderer.PlaybackRate = current ? 1 : 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( RemoveOnFinish && Playing && Networking.IsHost && _remove <= 0 ) Kill();
	}
}
