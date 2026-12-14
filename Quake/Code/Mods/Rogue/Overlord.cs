using Sandbox.Animation;

namespace Quake.Mods.Rogue;

public sealed class Overlord : Wrath
{
	[Property] public Graph Missile { get; set; }
	[Property] public string[] FleshGibs { get; set; }
	[Property] public string SmashSound { get; set; }
	[Property] public Transform[] Destinations { get; set; }
	[Property] public Color32[] TeleportColors { get; set; }
	private GameObject enemy;
	private TimeSince elapsed;
	private TimeUntil cooldown;
	private int hits;
	private float duration;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action.IsValid() || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		if ( WorldPosition.Distance( enemy.WorldPosition ) <= 100 )
		{
			int swing = Game.Random.Int( 0, 2 );
			Begin( Casts[swing], swing == 0 ? 1 : 1.4f );
		}
		else if ( cooldown <= 0 ) Begin( Missile, 1.2f );
	}

	private void Begin( Graph graph, float length )
	{
		Action = graph;
		duration = length;
		elapsed = 0;
		hits = 0;
	}

	protected override void UpdateAction()
	{
		if ( !Action.IsValid() ) return;
		if ( enemy.IsValid() )
		{
			if ( Action == Missile )
			{
				if ( hits == 0 && elapsed >= 0.5f )
				{
					hits++;
					var source = Renderer.WorldPosition;
					WrathBall.Launch( this, enemy, source + WorldRotation.Forward * 20 + Vector3.Up * 16,
						(enemy.WorldPosition + Vector3.Up * 34 - source).Normal );
					PlayVoice( CastSound );
					cooldown = 2;
				}
				if ( hits == 1 && elapsed >= 1.1f ) { hits++; TryTeleport(); }
			}
			else if ( Action == Casts[0] || Action == Casts[1] || Action == Casts[2] )
			{
				float first = Action == Casts[0] ? 0.6f : Action == Casts[1] ? 0.7f : 0.5f;
				if ( hits == 0 && elapsed >= first ) { hits++; Smash(); }
				if ( hits == 1 && Action == Casts[2] && elapsed >= 1 ) { hits++; Smash(); }
			}
		}
		if ( elapsed >= duration ) Action = null;
	}

	private void Smash()
	{
		if ( WorldPosition.Distance( enemy.WorldPosition ) > 100 || enemy.GetComponentInParent<IDamageable>() is not { } victim ) return;
		if ( Scene.Trace.Ray( Renderer.WorldPosition, enemy.WorldPosition + Vector3.Up * 24 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( enemy ).WithoutTags( "trigger" ).Run().Hit ) return;
		PlayVoice( SmashSound );
		victim.OnDamage( new DamageInfo( Game.Random.Float( 20, 30 ), GameObject, GameObject ) { Origin = Renderer.WorldPosition, Position = enemy.WorldPosition } );
	}

	private void TryTeleport()
	{
		if ( Destinations is not { Length: > 0 } || Game.Random.Float() > 0.75f ) return;
		if ( ArenaDestination.Find( this, Destinations, enemy ) is not { } spot ) return;
		var destination = spot.Position;
		ShowTeleport( Renderer.WorldPosition, destination + Vector3.Up * 24 + WorldRotation.Forward * 32 );
		WorldPosition = destination;
		Transform.ClearInterpolation();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowTeleport( Vector3 from, Vector3 to )
	{
		if ( Application.IsHeadless || TeleportColors is not { Length: > 0 } ) return;
		Splash.Teleport( from, TeleportColors );
		Splash.Teleport( to, TeleportColors );
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 ) return;
		float roll = Game.Random.Float();
		if ( roll > 0.2f ) return;
		NextPain = 2;
		Begin( Pains[roll < 0.15f ? 0 : 1], roll < 0.15f ? 1.4f : 1.1f );
		PlayVoice( PainSound );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		base.ConfigureCorpse( corpse );
		corpse.GetComponent<WrathDeath>().FleshGibs = FleshGibs;
	}
}
