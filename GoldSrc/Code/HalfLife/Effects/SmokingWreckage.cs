using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class SmokingWreckage : MapEntity
{
	[Property] public BBox SmokeBounds { get; set; }
	[Property] public float Lifetime { get; set; }
	TimeSince _age;
	TimeUntil _next;

	internal static SmokingWreckage Create( HalfLifeMount mount, Entity entity )
	{
		var go = MapBuilder.CreatePoint( entity );
		var wreck = go.AddComponent<SmokingWreckage>();
		var name = entity.GetString( "model" );
		if ( string.IsNullOrEmpty( name ) || mount.FindMountPath( name ) is not { } file ||
			Model.Load( $"mount://{mount.Ident}/{file}.vmdl" ) is not { IsError: false } model ) return wreck;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		MapBuilder.ApplyBody( renderer, entity );
		var sequence = entity.GetInt( "sequence" );
		if ( (uint)sequence < model.AnimationCount ) renderer.Sequence.Name = model.GetAnimationName( sequence );
		renderer.PlaybackRate = entity.GetFloat( "framerate", 1 );
		wreck.SmokeBounds = model.Bounds;
		return wreck;
	}

	internal static void SpawnCrash( Vector3 contact )
	{
		var go = new GameObject( false, "Apache crash smoke" );
		go.WorldPosition = contact;
		var wreck = go.AddComponent<SmokingWreckage>();
		// Retail's grounded Apache origin sits 64 units above the contact plane.
		wreck.SmokeBounds = new BBox( new Vector3( -200, -200, -64 ), new Vector3( 200, 200, 32 ) );
		wreck.Lifetime = 5;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	protected override void OnStart()
	{
		_age = 0;
		_next = 0.1f;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _next > 0 ) return;
		_next = 0.2f;
		if ( Lifetime > 0 )
		{
			if ( _age >= Lifetime ) { GameObject.Destroy(); return; }
			if ( Game.Random.Float( Lifetime ) < _age ) return;
		}
		Emit( SmokeBounds.Transform( WorldTransform ).RandomPointInside );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Emit( Vector3 position )
	{
		if ( !Application.IsDedicatedServer )
			Blast.SmokePuff( "Wreckage smoke", position, Game.Random.Int( 50, 99 ) * 0.1f, fps: Game.Random.Int( 8, 11 ) );
	}
}
