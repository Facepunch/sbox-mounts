using Sandbox.Animation;

namespace Quake;

public sealed class Ogre : Monster
{
	private FrameInterpolation pose;

	public enum Activity { Idle, Run, Shoot, Swing, Smash, PainA, PainB, PainC, PainD, PainE }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeSince AttackTime { get; private set; }
	[Property] public Graph Shoot { get; set; }
	[Property] public Graph Swing { get; set; }
	[Property] public Graph Smash { get; set; }
	[Property] public Graph[] Pain { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string SawSound { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public int VolleySize { get; set; } = 1;
	protected override float GibThreshold => -80;

	private GameObject enemy;
	private TimeUntil finish;
	private int nextFrame;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		AttackTime = 0;
		if ( WorldPosition.DistanceSquared( enemy.WorldPosition ) < 120 * 120 )
		{
			Action = Game.Random.Float() < 0.5f ? Activity.Swing : Activity.Smash;
			nextFrame = Action == Activity.Swing ? 4 : 5;
			finish = 1.4f;
			PlayVoice( SawSound );
			Movement?.MoveTo( enemy.WorldPosition, 40, 100, enemy );
		}
		else
		{
			Action = Activity.Shoot;
			nextFrame = 3;
			finish = 0.7f + (VolleySize - 1) * 0.3f;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			int last = Action switch { Activity.Shoot => VolleySize * 3, Activity.Swing or Activity.Smash => 10, _ => -1 };
			while ( enemy.IsValid() && nextFrame <= last && AttackTime >= nextFrame * 0.1f )
			{
				int frame = nextFrame;
				nextFrame += Action == Activity.Shoot ? 3 : 1;
				if ( Action == Activity.Shoot && Weapon is OgreWeapon gun )
				{
					PlayVoice( FireSound );
					gun.Fire( GameObject, enemy, frame / 3 - 1 );
				}
				else if ( Action != Activity.Shoot ) Saw();
			}
			if ( finish <= 0 ) Action = IsTravelling ? Activity.Run : Activity.Idle;
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Swing => Swing, Activity.Smash => Smash, Activity.Shoot => Shoot,
			>= Activity.PainA => Pain?.ElementAtOrDefault( (int)Action - (int)Activity.PainA ), _ => Idle };
		pose.SetGraph( Renderer, graph );
		if ( Action == Activity.Shoot )
		{
			int frame = System.Math.Clamp( (int)(AttackTime * 10), 0, 3 + VolleySize * 3 );
			if ( frame > 0 ) frame -= 3 * System.Math.Min( (frame - 1) / 3, VolleySize - 1 );
			pose.Show( Renderer, frame >= 2 ? frame - 1 : frame );
		}
	}

	private void Saw()
	{
		if ( WorldPosition.DistanceSquared( enemy.WorldPosition ) > 100 * 100 ) return;
		if ( !CanDamage( enemy ) ) return;
		float damage = (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) * 4;
		enemy.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( damage, GameObject, GameObject )
			{ Position = enemy.WorldPosition, Origin = WorldPosition, Tags = ["melee"] } );
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 ) return;
		float roll = Game.Random.Float();
		Action = roll < 0.25f ? Activity.PainA : roll < 0.5f ? Activity.PainB : roll < 0.75f ? Activity.PainC : roll < 0.88f ? Activity.PainD : Activity.PainE;
		finish = Action switch { Activity.PainA => 0.5f, Activity.PainB => 0.3f, Activity.PainC => 0.6f, Activity.PainD => 1.6f, _ => 1.5f };
		NextPain = Action >= Activity.PainD ? 2 : 1;
		PlayVoice( PainSound );
	}
}

public class OgreWeapon : Launcher
{
	public override void PrimaryAttack() => PostWeaponEvent( MonsterAttack.Windup );

	internal virtual void Fire( GameObject owner, GameObject target, int shot )
	{
		if ( Missile is not { IsError: false } ) return;
		var direction = (target.WorldPosition - owner.WorldPosition).Normal;
		SpawnProjectile( owner, owner.WorldPosition + Vector3.Up * 24, owner.WorldRotation, (direction * 600).WithZ( 200 ), 40 );
	}
}
