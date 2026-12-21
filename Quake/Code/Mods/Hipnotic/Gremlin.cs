using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

public sealed partial class Gremlin : Monster
{
	public enum Activity { Idle, Run, Claw, Lunge, Jump, Land, Pain, Feed, Birth }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeSince ActionTime { get; private set; }
	[Property] public Graph Claw { get; set; }
	[Property] public Graph Lunge { get; set; }
	[Property] public Graph Jump { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Graph ArmedIdle { get; set; }
	[Property] public Graph ArmedRun { get; set; }
	[Property] public Graph ArmedPain { get; set; }
	[Property] public Graph Fire { get; set; }
	[Property] public string AttackSound { get; set; }
	[Property] public string[] PainSounds { get; set; }
	protected override float GibThreshold => -35;
	private GameObject enemy;
	private bool acted;
	private TimeUntil firing;

	public override void OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		base.OnWeaponEvent( weapon, name );
		if ( name == WeaponEvents.Attack && weapon is Quake.Weapon ) firing = 0.6f;
	}

	private bool TrySteal( GameObject victim )
	{
		if ( victim.GetComponent<PlayerController>() is null || victim.GetComponent<BaseInventoryComponent>() is not { } pack
			|| pack.ActiveItem is not Quake.Weapon gun ) return false;
		int limit = gun switch { Shotgun { DoubleBarreled: true } => 20, Nailgun or Thunderbolt => 40, Launcher => 5, _ => 0 };
		if ( limit == 0 || Game.Random.Float() >= 0.2f || !pack.Transfer( gun, Inventory ) ) return false;

		Inventory.SetAmmo( gun.PrimaryAmmoType, pack.TakeAmmo( gun.PrimaryAmmoType, limit ) );
		Inventory.Switch( gun );
		EndCurrentSchedule();
		return true;
	}

	private void Begin( Activity action )
	{
		Action = action;
		ActionTime = 0;
		acted = false;
	}

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action is not (Activity.Idle or Activity.Run) || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		if ( WorldPosition.DistanceSquared( enemy.WorldPosition ) <= 100 * 100 )
		{
			if ( !TrySteal( enemy ) ) Begin( Game.Random.Float() < 0.3f ? Activity.Lunge : Activity.Claw );
		}
		else if ( IsOnGround ) Begin( Activity.Jump );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var gun = Inventory?.ActiveItem as Quake.Weapon;
		if ( Networking.IsHost && Health > 0 && gun.IsValid() && !Inventory.HasAmmo( gun.PrimaryAmmoType ) )
		{
			Inventory.Drop( gun );
			EndCurrentSchedule();
		}
		if ( Networking.IsHost && Health > 0 )
		{
			if ( !gun.IsValid() && Action is Activity.Idle or Activity.Run && search <= 0 )
				FindMeal();
			Advance();
		}
		if ( !Renderer.IsValid() ) return;
		var graph = gun.IsValid() && gun.IsHeld
			? Action == Activity.Pain ? ArmedPain : firing > 0 ? Fire : IsTravelling ? ArmedRun : ArmedIdle
			: Action switch { Activity.Run => TravelGraph, Activity.Claw => Claw, Activity.Lunge => Lunge,
			Activity.Jump or Activity.Land => Jump, Activity.Pain => Pain, Activity.Feed => Feed, Activity.Birth => Birth, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
		if ( Action is Activity.Jump or Activity.Land )
		{
			int tick = (int)(ActionTime * 10);
			Renderer.Animation.Parameters.TrySet( "frame", (float)(Action == Activity.Land ? 11 + System.Math.Min( 4, tick ) : System.Math.Min( 10, tick )) );
		}
	}

	private void Advance()
	{
		switch ( Action )
		{
			case Activity.Feed:
				if ( !meal.IsValid() || meal.GameObject.IsDestroyed || !CanReachMeal() ) Begin( Activity.Idle );
				else if ( ActionTime >= nextBite * 0.1f )
				{
					nextBite += nextBite % 13 == 5 ? 2 : 11;
					PlayVoice( BiteSound );
					if ( meal.Bite() )
					{
						Health = System.Math.Min( MaxHealth, Health + Game.Random.Float( 150, 250 ) );
						TrySplit();
						Begin( Activity.Idle );
					}
				}
				break;
			case Activity.Birth:
				if ( ActionTime >= 0.6f ) Begin( Activity.Idle );
				break;
			case Activity.Claw or Activity.Lunge:
				if ( !acted && ActionTime >= (Action == Activity.Claw ? 0.5f : 0.7f) )
				{
					acted = true;
					if ( enemy.IsValid() && WorldPosition.DistanceSquared( enemy.WorldPosition ) <= 100 * 100
						&& !Scene.Trace.Ray( EyePosition, enemy.WorldPosition + Vector3.Up * 24 ).IgnoreGameObjectHierarchy( GameObject )
							.IgnoreGameObjectHierarchy( enemy ).WithoutTags( "trigger" ).Run().Hit )
					{
						PlayVoice( AttackSound );
						Hit( enemy, Game.Random.Float( 10, 15 ) );
					}
				}
				if ( ActionTime >= 1.1f ) Begin( Activity.Idle );
				break;
			case Activity.Jump:
				if ( !acted && ActionTime >= 0.4f )
				{
					if ( !IsOnGround ) { Begin( Activity.Idle ); break; }
					acted = true;
					var direction = enemy.IsValid() ? (enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal : WorldRotation.Forward;
					Launch( direction * 300 + Vector3.Up * 300 );
				}
				else if ( acted && IsOnGround ) Begin( Activity.Land );
				break;
			case Activity.Land or Activity.Pain:
				if ( ActionTime >= (Action == Activity.Land ? 0.5f : 0.4f) ) Begin( Activity.Idle );
				break;
			default:
				Action = IsTravelling ? Activity.Run : Activity.Idle;
				break;
		}
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || Action == Activity.Jump && acted ) return;
		NextPain = 1;
		Begin( Activity.Pain );
		if ( PainSounds is { Length: > 0 } ) PlayVoice( Game.Random.FromArray( PainSounds ) );
	}
}

public sealed class GremlinClaws : MonsterAttack
{
	protected override bool OnDrop() => false;
}
