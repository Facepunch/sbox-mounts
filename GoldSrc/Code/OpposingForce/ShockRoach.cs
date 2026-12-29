using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Shock Roach" ), Category( "Opposing Force" )]
[NpcDefinition( "monster_shockroach", "w_shock_rifle", MonsterClass.AlienPrey, 10, 12, 4, 90, Mount = "opfor",
	Attack = NpcAttack.Leap, Damage = 10, Range = 256, Blood = BloodColor.Yellow )]
public sealed class ShockRoach : Headcrab
{
	private const float ShellGrace = 2;
	private const float Lifespan = 10;
	private TimeSince _age;

	internal override Vector3 HullCenter => WorldPosition + Vector3.Up * 2;
	internal override NpcSounds Sounds { get; } = new( Hit: "shockroach/shock_bite.wav" );

	protected override void OnStart()
	{
		_age = 0;
		base.OnStart();
	}

	protected override void Think()
	{
		if ( _age >= Lifespan )
		{
			Health = 0;
			return;
		}
		base.Think();
	}

	internal override void IdleSound() { }
	internal override void OnEnemySpotted( GameObject target ) { }
	internal override void PainSound() { }
	internal override void DeathSound() { }

	internal override void LeapSound( bool airborne )
	{
		if ( airborne )
			EmitSound( $"shockroach/shock_jump{Game.Random.Int( 1, 2 )}.wav", WorldPosition, attenuation: GoldSrcSoundEvents.Idle );
	}

	internal override bool TryCapture( GameObject other )
	{
		var player = other.GetComponentInParent<PlayerController>();
		var inventory = player?.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() || inventory.Items.Any( item => item is ShockRifle ) ) return false;
		if ( inventory.Pickup( ShockRifle.PickupPath ) is not ShockRifle ) return false;
		GameObject.Destroy();
		return true;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		base.ModifyDamage( damage );
		if ( _age < ShellGrace ) damage.Cancelled = true;
	}
}
