using Sandbox.Animation;

namespace Quake;

public sealed class Scrag : Monster
{
	private FrameInterpolation pose;

	public enum Activity { Hover, Fly, Attack, Pain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeSince AttackTime { get; private set; }
	[Property] public Graph Attack { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Model Spike { get; set; }
	[Property] public string AttackSound { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string PainSound { get; set; }
	protected override float GibThreshold => -40;

	private GameObject enemy;
	private Vector3 origin, right;
	private int remaining;
	private TimeUntil finish;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || remaining > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		origin = WorldPosition + Vector3.Up * 54 + WorldRotation.Forward * 14;
		right = WorldRotation.Right;
		remaining = 2;
		Action = Activity.Attack;
		AttackTime = 0;
		finish = 1;
		PlayVoice( AttackSound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			while ( remaining > 0 && AttackTime >= (remaining == 2 ? 0.3f : 0.8f) )
			{
				var side = remaining-- == 2 ? -right : right;
				if ( !enemy.IsValid() ) continue;
				var start = origin + side * 14;
				var direction = enemy.WorldPosition + Vector3.Up * 24 - side * 13 - start;
				if ( direction.IsNearlyZero() ) continue;
				PlayVoice( AttackSound );
				Nail.Launch( GameObject, GameObject, Spike, new Transform( start, Rotation.LookAt( direction ) ), 9, 600, 6, HitSound, impact: Nail.ImpactKind.Scrag );
			}
			if ( finish <= 0 ) Action = IsTravelling ? Activity.Fly : Activity.Hover;
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Fly => TravelGraph, Activity.Attack => Attack, Activity.Pain => Pain, _ => Idle };
		pose.SetGraph( Renderer, graph );
		if ( Action == Activity.Attack )
		{
			int frame = System.Math.Clamp( (int)(AttackTime * 10), 0, 9 );
			pose.Show( Renderer, frame <= 5 ? frame : 10 - frame );
		}
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		corpse.Tags.Add( "debris", "nocollide_props" );
		corpse.AddComponent<SphereCollider>().Radius = 8;
		var body = corpse.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.Locking = new() { Roll = true, Pitch = true, Yaw = true };
		body.Velocity = new Vector3( Game.Random.Float( -200, 200 ), Game.Random.Float( -200, 200 ), Game.Random.Float( 100, 200 ) );
	}

	protected override void OnPain( float damage )
	{
		PlayVoice( PainSound );
		if ( Game.Random.Float( 0, 70 ) > damage ) return;
		Action = Activity.Pain;
		finish = 0.4f;
	}
}

public sealed class ScragSpikes : MonsterAttack { }
