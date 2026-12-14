using Sandbox.Animation;

namespace Quake;

public sealed class Knight : Monster
{
	public enum Activity { Stand, Run, Attack, Charge, Pain, LongPain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Property] public Graph Attack { get; set; }
	[Property] public Graph Charge { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Graph LongPain { get; set; }
	[Property] public string SwordSound { get; set; }
	[Property] public string SwordSound2 { get; set; }
	[Property] public string PainSound { get; set; }
	protected override float GibThreshold => -40;

	private static readonly int[] AttackSteps = [0, 7, 4, 0, 3, 4, 1, 3, 1, 5];
	private GameObject enemy;
	private TimeUntil finish;
	private TimeSince attackTime;
	private int nextFrame;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		bool charge = WorldPosition.DistanceSquared( enemy.WorldPosition ) >= 80 * 80;
		Action = charge ? Activity.Charge : Activity.Attack;
		nextFrame = 1;
		finish = charge ? 1.1f : 1f;
		attackTime = 0;
		PlayVoice( charge && Game.Random.Float() < 0.5f ? SwordSound2 : SwordSound );
		AttackFrame( 0 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			if ( enemy.IsValid() )
			{
				int frames = Action == Activity.Charge ? 11 : AttackSteps.Length;
				while ( nextFrame < frames && enemy.IsValid() && attackTime >= nextFrame * 0.1f )
					AttackFrame( nextFrame++ );
			}
			if ( finish <= 0 )
			{
				enemy = null;
				Action = IsTravelling ? Activity.Run : Activity.Stand;
			}
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Attack => Attack, Activity.Charge => Charge,
			Activity.Pain => Pain, Activity.LongPain => LongPain, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	private void AttackFrame( int frame )
	{
		bool charge = Action == Activity.Charge;
		bool sideStep = charge && frame is >= 1 and <= 9;
		int step = charge ? (frame == 10 ? 10 : 20) : AttackSteps[frame];
		SwordStep( enemy, step, sideStep );

		bool strike = charge ? frame is >= 4 and <= 8 : frame is >= 5 and <= 7;
		if ( strike && (!sideStep || CanDamage( enemy )) ) SwordStrike( enemy );
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 ) return;
		enemy = null;
		Action = Game.Random.Float() < 0.85f ? Activity.Pain : Activity.LongPain;
		finish = Action == Activity.Pain ? 0.3f : 1.1f;
		NextPain = 1;
		PlayVoice( PainSound );
	}
}

public sealed class KnightSword : MonsterAttack { }
