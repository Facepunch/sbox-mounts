using Sandbox.Animation;

namespace Quake;

public sealed class Rotfish : Monster
{
	private FrameInterpolation pose;

	public enum Activity { Idle, Swim, Bite, Pain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeSince ActionTime { get; private set; }
	[Property] public Graph Bite { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public string BiteSound { get; set; }
	[Property] public string IdleSound { get; set; }
	protected override float GibThreshold => float.NegativeInfinity;
	private GameObject prey;
	private int bites;
	private TimeUntil nextIdleSound;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action is Activity.Bite or Activity.Pain || !Senses.IsValid() ) return;
		prey = Senses.FindBestTarget();
		if ( !prey.IsValid() ) return;
		Action = Activity.Bite;
		ActionTime = 0;
		bites = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			while ( Action == Activity.Bite && bites < 3 && ActionTime >= 0.2f + bites * 0.6f )
			{
				bites++;
				if ( !prey.IsValid() || WorldPosition.DistanceSquared( prey.WorldPosition ) > 60 * 60 ) continue;
				PlayVoice( BiteSound );
				Hit( prey, (Game.Random.Float() + Game.Random.Float()) * 3 );
			}
			if ( Action switch { Activity.Bite => ActionTime >= 1.8f, Activity.Pain => ActionTime >= 0.9f, _ => true } )
			{
				var next = IsTravelling ? Activity.Swim : Activity.Idle;
				if ( next != Action ) { Action = next; ActionTime = 0; }
			}
			if ( Action == Activity.Swim && nextIdleSound <= 0 )
			{
				nextIdleSound = 0.9f;
				if ( Game.Random.Float() < 0.5f ) PlayVoice( IdleSound );
			}
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Swim => TravelGraph, Activity.Bite => Bite, Activity.Pain => Pain, _ => Idle };
		pose.SetGraph( Renderer, graph );
		if ( Action == Activity.Swim && graph == Run ) pose.Show( Renderer, (int)(ActionTime * 10) % 9 * 2 );
	}

	protected override void OnPain( float damage )
	{
		Action = Activity.Pain;
		ActionTime = 0;
	}
}

public sealed class FishTeeth : MonsterAttack { }
