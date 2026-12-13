using Sandbox.Animation;
using Sandbox.Npcs.Layers;

namespace Quake.Mods.Mg3;

internal sealed class OrbPrefab( string game ) : MonsterPrefab( game, "progs/teleporter_eye_blink.mdl", "Orb", 160, 80, 32, 88, flight: FlyingLayer.FlyingBounds.Anywhere )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		var orb = go.AddComponent<Orb>();
		orb.DisplayName = go.Name;
		orb.Renderer = renderer;
		orb.Health = orb.MaxHealth = 300;
		orb.Idle = orb.Run = orb.Walk = renderer.Animation.Graph = Graph.Load( $"{path}/0-2.frames.ag" );
		orb.Death = Graph.Load( $"{path}/1-2.ag" );
		orb.DeathSound = Host.AssetPath( game, "sound/orb/orb_death.wav", "vsnd" );
		orb.PainSound = Host.AssetPath( game, "sound/orb/orb_pain.wav", "vsnd" );
		orb.DeathColors = PaletteBurst.Colors( Host.GetPalette( game ), 244, 3 );
		if ( Host.AssetPath( game, "progs/rogue/sphere.mdl", "vmdl" ) is { } sphere ) orb.Sphere = Model.Load( sphere );
		orb.Weapon = AddAttack<OrbVolley>( go, "Orb volley", range: 1000, delay: 0.1f );
		go.Tags.Add( "quake_orb_immune" );
	}
}

public sealed class Orb : Monster
{
	[Property] public Model Sphere { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public Color32[] DeathColors { get; set; }
	[Sync( SyncFlags.FromHost )] private int Frame { get; set; }
	protected override float GibThreshold => float.NegativeInfinity;
	private GameObject enemy;
	private int volleys;
	private TimeUntil nextShot;
	private TimeUntil ready;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || ready > 0 || volleys > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		volleys = 1 + (int)System.MathF.Round( Game.Random.Float( 0, 3 ) );
		nextShot = 0.5f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 && volleys > 0 )
		{
			Frame = nextShot > 0.4f ? 0 : nextShot > 0.3f ? 1 : 2;
			if ( nextShot <= 0 )
			{
				if ( enemy.IsValid() ) Fire();
				Frame = 0;
				nextShot = 0.6f;
				if ( --volleys == 0 ) ready = 2.2f;
			}
		}
		if ( Renderer.IsValid() ) Renderer.Animation.Parameters.TrySet( "frame", (float)Frame );
	}

	private void Fire()
	{
		var origin = WorldPosition + Vector3.Up * 24;
		var target = enemy.WorldPosition + Vector3.Up * 24;
		if ( target.DistanceSquared( origin ) < 1 ) return;
		var aim = Rotation.LookAt( target - origin );
		origin += aim.Forward * 15;
		var speed = (Level.IsValid() ? Level.Skill : Skill.Normal) switch { Skill.Easy => 400, Skill.Nightmare => 500, _ => 450 };
		var velocity = enemy.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero;
		var lead = target + velocity.WithZ( 0 ) * (target.Distance( origin ) / (4 * speed));
		int shots = 4 + (int)System.MathF.Round( Game.Random.Float( 0, 2 ) );
		for ( int i = 0; i < shots; i++ )
		{
			var dir = ((lead - origin).Normal + aim.Right * Game.Random.Float( -0.1f, 0.1f ) + aim.Up * Game.Random.Float( -0.1f, 0.1f )).Normal;
			Nail.Launch( GameObject, GameObject, Sphere, new Transform( origin + dir * 8, Rotation.LookAt( dir ) ),
				18, speed + Game.Random.Float( -100, 100 ), immuneTag: "quake_orb_immune" );
		}
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || Game.Random.Float( 0, 200 ) > damage ) return;
		volleys = 0;
		Frame = 0;
		ready = 0.6f;
		NextPain = 8;
		PlayVoice( PainSound );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		corpse.AddComponent<SphereCollider>().Radius = 1;
		var body = corpse.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.Velocity = new Vector3( Game.Random.Float( -200, 200 ), Game.Random.Float( -200, 200 ), Game.Random.Float( 150, 300 ) );
		corpse.AddComponent<OrbImpact>().Colors = DeathColors;
	}
}

public sealed class OrbVolley : MonsterAttack { }

[Hide]
public sealed class OrbImpact : Component, Component.ICollisionListener
{
	[Property] public Color32[] Colors { get; set; }
	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		PaletteBurst.Show( WorldPosition, Colors );
		Blast.Damage( this, GameObject, WorldPosition, 100 );
		GameObject.Destroy();
	}
}
