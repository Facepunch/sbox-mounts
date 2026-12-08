using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class SmokeEmitter : MapEntity
{
	[Property] public int PuffCount { get; set; }
	[Property] public float PuffScale { get; set; }
	[Property] public float Radius { get; set; }
	TimeUntil _nextPuff;
	int _emitted;

	internal static SmokeEmitter Create( Entity entity )
	{
		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		var emitter = go.AddComponent<SmokeEmitter>();
		emitter.PuffCount = (int)System.MathF.Ceiling( entity.GetFloat( "health" ) );
		emitter.PuffScale = entity.GetFloat( "scale" );
		emitter.Radius = entity.GetFloat( "dmg" );
		return emitter;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _nextPuff > 0 ) return;
		var offset = new Vector3( Game.Random.Float( -Radius, Radius ), Game.Random.Float( -Radius, Radius ), 0 );
		ShowPuff( WorldPosition + offset, PuffScale );
		if ( ++_emitted >= PuffCount ) GameObject.Destroy();
		else _nextPuff = Game.Random.Float( 0.1f, 0.2f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowPuff( Vector3 origin, float scale ) => Emit( origin, scale );

	internal static void Emit( Vector3 origin, float scale )
	{
		if ( Application.IsDedicatedServer ) return;
		Blast.SmokePuff( "Smoke puff", origin, Game.Random.Int( (int)scale, (int)(scale * 1.1f) ) * 0.1f, fps: Game.Random.Int( 8, 14 ) );
	}
}
