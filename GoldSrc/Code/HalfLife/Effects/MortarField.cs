using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class MortarField : MapEntity
{
	[Property] public Vector3 Size { get; set; }
	[Property] public float Spread { get; set; }
	[Property] public int Count { get; set; }
	[Property] public int Control { get; set; }
	[Property] public string XController { get; set; }
	[Property] public string YController { get; set; }

	internal static MortarField Create( Entity entity, BBox bounds )
	{
		var go = MapBuilder.CreatePoint( entity );
		go.WorldPosition += bounds.Center;
		var field = go.AddComponent<MortarField>();
		field.Size = bounds.Size;
		field.Spread = entity.GetFloat( "m_flSpread" );
		field.Count = entity.GetInt( "m_iCount" );
		field.Control = entity.GetInt( "m_fControl" );
		field.XController = entity.GetString( "m_iszXController" );
		field.YController = entity.GetString( "m_iszYController" );
		return field;
	}

	float Coordinate( string controller )
	{
		if ( Control == 2 && Map.IsValid() && !string.IsNullOrEmpty( controller ) )
			foreach ( var entity in Map.Entities )
				if ( entity is MomentaryRotButton button && button.IsValid() && button.TargetName == controller )
					return button.Fraction;
		return Game.Random.Float( 0, 1 );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var top = WorldPosition + Vector3.Up * (Size.z * 0.5f);
		var center = Control == 1 && activator.IsValid() ? activator.WorldPosition.WithZ( top.z )
			: top + new Vector3( (Coordinate( XController ) - 0.5f) * Size.x, (Coordinate( YController ) - 0.5f) * Size.y, 0 );
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			mount.NpcAudio.Emit( "weapons/mortar.wav", WorldPosition, pitch: Game.Random.Float( 0.95f, 1.24f ), attenuation: 0 );
		float delay = 2.5f;
		for ( int i = 0; i < Count; i++ )
		{
			var start = center + new Vector3( Game.Random.Float( -Spread, Spread ), Game.Random.Float( -Spread, Spread ), 0 );
			var hit = Scene.Trace.Ray( start, start + Vector3.Down * 4096 ).WithoutTags( "player", "playercontroller", "npc", "trigger" ).Run();
			var strike = new GameObject( true, "monster_mortar" ) { NetworkMode = NetworkMode.Never, WorldPosition = hit.EndPosition };
			if ( Map.IsValid() ) strike.SetParent( Map.GameObject, true );
			if ( i == 0 ) Scene.GetSystem<Sandbox.Npcs.NpcSystem>()?.EmitStimulus( TimedGrenade.DangerStimulus, hit.EndPosition, strike, 400, 0.3f );
			Strike( strike, activator, delay );
			delay += Game.Random.Float( 0.2f, 0.5f );
		}
	}

	static async void Strike( GameObject strike, GameObject owner, float delay )
	{
		await GameTask.DelaySeconds( delay );
		if ( !strike.IsValid() ) return;
		var spot = strike.WorldPosition;
		var hit = strike.Scene.Trace.Ray( spot + Vector3.Up * 1024, spot + Vector3.Down * 1024 ).WithoutTags( "trigger" ).Run();
		Flash( spot );
		Blast.Detonate( strike, owner.IsValid() ? owner : strike, hit.EndPosition, hit.Normal, 200, hit.Hit, mortar: true );
		ScreenEffects.Shake( strike.Scene, hit.EndPosition, 25, 150, 1, 750 );
		strike.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Flash( Vector3 spot ) => EnergyBeam.Show( spot, spot + Vector3.Up * 1024, new Color32( 255, 160, 100, 128 ), "lgtning", "Mortar flash", 4, 0.1f );
}
