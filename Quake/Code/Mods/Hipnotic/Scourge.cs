using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

public sealed class Scourge : Monster
{
	public enum Activity { Idle, Run, Shoot, Sting, Pain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Property] public Graph Shoot { get; set; }
	[Property] public Graph Sting { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Model Spike { get; set; }
	[Property] public string SwingSound { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public string PainSound { get; set; }
	protected override float GibThreshold => -35;

	private GameObject enemy;
	private TimeSince elapsed;
	private TimeUntil finish;
	private int nextFrame;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		Action = WorldPosition.DistanceSquared( enemy.WorldPosition ) <= 100 * 100 ? Activity.Sting : Activity.Shoot;
		finish = Action == Activity.Sting ? 1.1f : 0.8f;
		elapsed = 0;
		nextFrame = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			int frames = Action == Activity.Sting ? 11 : 8;
			while ( enemy.IsValid() && nextFrame < frames && elapsed >= nextFrame * 0.1f )
				AttackFrame( nextFrame++ );
			if ( finish <= 0 )
			{
				enemy = null;
				Action = IsTravelling ? Activity.Run : Activity.Idle;
			}
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Shoot => Shoot, Activity.Sting => Sting, Activity.Pain => Pain, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	private void AttackFrame( int frame )
	{
		var target = enemy.WorldPosition + Vector3.Up * 24;
		if ( Action == Activity.Shoot )
		{
			float offset = (frame % 4) switch { 0 => 40, 1 => -56, 2 => -40, _ => 56 };
			var origin = WorldPosition + Vector3.Up * 5 + WorldRotation.Right * offset + WorldRotation.Forward * 14;
			var direction = target + WorldRotation.Forward * 200 - origin;
			PlayVoice( FireSound );
			Nail.Launch( GameObject, GameObject, Spike, new Transform( origin, Rotation.LookAt( direction ) ), 9 );
		}
		else if ( frame == 4 ) PlayVoice( SwingSound );
		else if ( frame == 6 && WorldPosition.DistanceSquared( enemy.WorldPosition ) <= 100 * 100
			&& !Scene.Trace.Ray( EyePosition, target ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( enemy ).WithoutTags( "trigger" ).Run().Hit )
		{
			Hit( enemy, (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) * 40 );
			PlayVoice( HitSound );
		}
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || Game.Random.Float( 50 ) > damage ) return;
		NextPain = 2;
		enemy = null;
		Action = Activity.Pain;
		finish = 0.5f;
		PlayVoice( PainSound );
	}
}

public sealed class ScourgeAttack : MonsterAttack { }
