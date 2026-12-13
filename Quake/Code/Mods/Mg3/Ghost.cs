using Sandbox.Animation;

namespace Quake.Mods.Mg3;

internal sealed class GhostPrefab( string game ) : EntityPrefab( game, "progs/player.mdl", "Ghost" )
{
	internal const string Item = "npcs/ghost.prefab";

	protected override void Build( GameObject go, Model model, string path )
	{
		var ghost = go.AddComponent<Ghost>();
		ghost.Visual = go.AddComponent<SkinnedModelRenderer>();
		ghost.Visual.Model = model;
		ghost.Visual.UseAnimGraph = true;
		Graph Clip( string sequence ) => Graph.Load( $"{path}/{sequence}.ag" );
		ghost.Idle = ghost.Visual.Animation.Graph = Clip( "12-16.loop" );
		ghost.Run = Clip( "6-11.loop" );
		ghost.Deaths = [Clip( "50-60" ), Clip( "61-69" ), Clip( "70-84" ), Clip( "85-93" ), Clip( "94-102" )];
		ghost.Sounds = Enumerable.Range( 1, 5 ).Select( n => Host.AssetPath( GameDirectory, $"sound/player/death{n}.wav", "vsnd" ) ).Where( s => s is not null ).ToArray();
		ghost.Colors = PaletteBurst.Colors( Host.GetPalette( GameDirectory ), 7, 8 );
		var hull = go.AddComponent<BoxCollider>();
		hull.Center = Vector3.Up * 4;
		hull.Scale = new Vector3( 32, 32, 56 );
		var touch = go.AddComponent<BoxCollider>();
		touch.Center = hull.Center;
		touch.Scale = hull.Scale + Vector3.One * 2;
		touch.IsTrigger = true;
	}
}

public sealed class Ghost : Component, Component.IDamageable, Component.ITriggerListener
{
	[Property] public SkinnedModelRenderer Visual { get; set; }
	[Property] public Graph Idle { get; set; }
	[Property] public Graph Run { get; set; }
	[Property] public Graph[] Deaths { get; set; }
	[Property] public string[] Sounds { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public float Radius { get; set; } = 128;
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 10;
	public float MaxHealth => 10;
	private const int Standing = -2, Running = -1;
	[Sync( SyncFlags.FromHost )] private int pose { get; set; } = Standing;
	private Vector3 home;
	private TimeUntil next;
	private static readonly float[] Duration = [1, 0.8f, 1.4f, 0.8f, 0.8f];
	private static float IdleTime() => (3 + System.MathF.Round( Game.Random.Float( 0, 5 ) )) * 0.5f;

	protected override void OnStart()
	{
		home = WorldPosition;
		next = IdleTime();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( next <= 0 )
		{
			if ( pose >= 0 )
			{
				Vanish();
				GameObject.Destroy();
				return;
			}
			if ( pose == Standing )
			{
				var dir = home + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * Radius - WorldPosition;
				if ( !dir.WithZ( 0 ).IsNearlyZero() ) WorldRotation = Rotation.LookAt( dir.WithZ( 0 ) );
				pose = Running;
				next = 0.6f;
			}
			else { pose = Standing; next = IdleTime(); }
		}
		if ( pose != Running ) return;
		var end = WorldPosition + WorldRotation.Forward * (150 * Time.Delta);
		var hit = Scene.Trace.Box( new BBox( new Vector3( -16, -16, -24 ), new Vector3( 16, 16, 32 ) ).Grow( -0.03125f ), WorldPosition, end )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		WorldPosition = hit.EndPosition;
	}

	protected override void OnUpdate()
	{
		if ( !Visual.IsValid() ) return;
		var graph = pose switch { Standing => Idle, Running => Run, _ => Deaths?[pose] };
		if ( Visual.Animation.Graph != graph ) Visual.Animation.Graph = graph;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.IsValid() && other.GetComponentInParent<PlayerController>() is { } player && CampaignLoadout.Vitals( player ) is { Health: > 0 } ) Die();
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || pose >= 0 || hit.Damage <= 0 ) return;
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health <= 0 ) Die();
	}

	private void Die()
	{
		if ( !Networking.IsHost || pose >= 0 ) return;
		pose = Game.Random.Int( 0, Duration.Length - 1 );
		next = Duration[pose];
		if ( Sounds is { Length: > 0 } ) MapAudio.Play( Game.Random.FromArray( Sounds ), WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Vanish()
	{
		if ( !Application.IsHeadless && Colors is { Length: > 0 } ) Splash.Teleport( WorldPosition, Colors );
	}
}
