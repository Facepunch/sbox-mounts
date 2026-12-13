using Sandbox.Animation;

namespace Quake;

public class Shambler : Monster, IBlastResistance
{
	private FrameInterpolation pose, chargePose;

	public enum Activity { Stand, Run, Smash, Left, Right, Lightning, Pain, LongLightning }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Property] public bool Nightmare { get; set; }
	[Property] public Graph Smash { get; set; }
	[Property] public Graph Left { get; set; }
	[Property] public Graph Right { get; set; }
	[Property] public Graph Magic { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public string SwingSound { get; set; }
	[Property] public string LeftSound { get; set; }
	[Property] public string ContactSound { get; set; }
	[Property] public string ChargeSound { get; set; }
	[Property] public string DischargeSound { get; set; }
	[Property] public string PainSound { get; set; }
	protected override float GibThreshold => -60;
	float IBlastResistance.BlastDamageScale => 0.5f;
	private GameObject enemy;
	[Sync( SyncFlags.FromHost )] public TimeSince AttackTime { get; private set; }
	[Property] public SkinnedModelRenderer Charge { get; set; }
	private TimeUntil finish;
	private int hits;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		Attack( ChooseAttack( enemy.WorldPosition ) );
	}

	protected virtual Activity ChooseAttack( Vector3 target )
	{
		var chance = Game.Random.Float();
		return WorldPosition.DistanceSquared( target ) >= 100 * 100 ? Activity.Lightning
			: Health == MaxHealth || chance > 0.6f ? Activity.Smash : chance > 0.3f ? Activity.Right : Activity.Left;

	}

	protected virtual int PulseCount => Nightmare ? 4 : 3;
	private bool Casting => Action is Activity.Lightning or Activity.LongLightning;
	private int FirstPulse => Action == Activity.LongLightning ? 11 : 7;

	private void Attack( Activity action )
	{
		Action = action;
		AttackTime = 0;
		hits = 0;
		finish = action is Activity.Left or Activity.Right ? 0.9f : action == Activity.LongLightning ? 1.6f : 1.2f;
		PlayVoice( action switch { Activity.Lightning or Activity.LongLightning => ChargeSound, Activity.Left => LeftSound, _ => SwingSound } );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 ) Advance();
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Smash => Smash, Activity.Left => Left,
			Activity.Right => Right, Activity.Lightning or Activity.LongLightning => Magic, Activity.Pain => Pain, _ => Idle };
		pose.SetGraph( Renderer, graph );
		int tick = System.Math.Clamp( (int)(AttackTime * 10), 0, FirstPulse + 4 );
		if ( Casting )
			pose.Show( Renderer, Action == Activity.LongLightning ? LongMagicFrames[tick] : MagicFrame( tick ) );
		if ( Charge.IsValid() )
		{
			Charge.Enabled = Casting && tick >= 2 && tick < FirstPulse;
			if ( Charge.Enabled ) chargePose.Show( Charge, ChargeFrames[tick] );
			else chargePose = default;
		}
	}

	private static readonly int[] LongMagicFrames = [0, 1, 2, 2, 2, 3, 4, 3, 4, 3, 4, 5, 8, 9, 10, 11];
	private static readonly int[] ChargeFrames = [0, 0, 0, 0, 0, 1, 2, 3, 2, 1, 2];

	internal static int MagicFrame( int tick ) => tick switch { 3 or 4 => 2, >= 5 and <= 7 => tick - 2, _ => tick };

	private void Advance()
	{
		if ( enemy.IsValid() )
		{
			if ( Casting )
			{
				while ( hits < PulseCount && AttackTime >= (FirstPulse + hits) * 0.1f )
				{
					if ( hits++ == 0 ) PlayVoice( DischargeSound );
					if ( Weapon is ShamblerAttack attack ) attack.Pulse( WorldPosition, enemy.WorldPosition );
				}
			}
			else if ( hits == 0 && AttackTime >= (Action == Activity.Smash ? 0.9f : 0.6f) )
			{
				hits++;
				if ( WorldPosition.DistanceSquared( enemy.WorldPosition ) <= 100 * 100 && (Action != Activity.Smash || CanDamage( enemy )) )
				{
					Hit( enemy, (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) * (Action == Activity.Smash ? 40 : 20) );
					PlayVoice( ContactSound );
				}
			}
		}
		if ( finish > 0 ) return;
		if ( enemy.IsValid() && Action is (Activity.Left or Activity.Right) && Game.Random.Float() < 0.5f )
		{
			Attack( Action == Activity.Left ? Activity.Right : Activity.Left );
			return;
		}
		enemy = null;
		Action = IsTravelling ? Activity.Run : Activity.Stand;
	}

	protected override void OnPain( float damage )
	{
		PlayVoice( PainSound );
		if ( NextPain > 0 || Game.Random.Float( 0, 400 ) > damage ) return;
		enemy = null;
		Action = Activity.Pain;
		finish = 0.6f;
		NextPain = 2;
	}
}

public sealed class ShamblerAttack : LightningWeapon
{
	public override void PrimaryAttack() => PostWeaponEvent( MonsterAttack.Windup );

	[Property] public float MaxReach { get; set; } = 600;

	internal void Pulse( Vector3 feet, Vector3 target )
	{
		var start = feet + Vector3.Up * 64;
		var delta = target + Vector3.Up * 40 - start;
		Strike( start, feet + Vector3.Up * 24 + delta.Normal * System.Math.Clamp( delta.Length, 600, MaxReach ), start, Vector3.Zero, 10 );
	}
}
