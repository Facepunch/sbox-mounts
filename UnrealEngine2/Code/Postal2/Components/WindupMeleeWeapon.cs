using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class WindupMeleeWeapon : BloodMeleeWeapon
{
	[Property] public float PrepTime { get; set; }
	[Property] public float PrepVariation { get; set; }
	[Property] public float ThrowPrep { get; set; }
	[Property] public float ThrowVariation { get; set; }

	[Property] public float ThrowContact { get; set; }
	[Property] public string BounceSoundPath { get; set; }
	[Property] public GameObject SparkPrefab { get; set; }
	[Property] public GameObject SmokePrefab { get; set; }
	[Property] public GameObject WakePrefab { get; set; }
	[Property] public Model FlightModel { get; set; }
	[Property] public string ThrowWallSoundPath { get; set; }
	[Property] public string ThrowBodySoundPath { get; set; }
	[Property] public string FlightSoundPath { get; set; }
	[Property] public float FlightSoundInterval { get; set; }
	[Property] public float ThrowSpeed { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public float FlightInterval { get; set; }
	[Property] public float FlightTime { get; set; }
	[Property] public float FallAcceleration { get; set; }
	[Property] public Vector2 AlertSize { get; set; }
	[Property] public float ThrowRadius { get; set; }
	[Property] public float ThrowDamage { get; set; }
	[Property] public float ThrowMultiplayerDamage { get; set; }
	[Property] public float ThrowMomentum { get; set; }

	protected abstract ThrownMeleeWeapon CreateProjectile( GameObject projectile );

	TimeUntil? windup, release;
	bool throwing;

	public override bool CanPrimaryAttack() => windup is null && release is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => ThrowPrep > 0 && windup is null && release is null && base.CanSecondaryAttack();

	public override void PrimaryAttack() => Prepare( false );
	public override void SecondaryAttack() => Prepare( true );

	void Prepare( bool alternate )
	{
		float extra = Game.Random.Float( 0, alternate ? ThrowVariation : PrepVariation );
		throwing = alternate;
		AlertWindup( alternate );
		windup = (alternate ? ThrowPrep : PrepTime) / (1 + extra);
		if ( WeaponModel?.Renderer is not { } renderer ) return;
		renderer.Animation.Parameters.TrySet( "prep_speed_extra", extra );
		renderer.Animation.Parameters.TryTrigger( alternate ? "prep_throw" : "prep_swing" );
	}

	void ReleaseSwing( bool alternate )
	{
		if ( !alternate )
		{
			StartSwing( "b_attack", PrimaryDelay, PrimaryContact, Game.Random.Float( 0, SpeedVariation ) );
			return;
		}
		SetNextFire( SecondaryDelay );
		release = ThrowContact;
		PlaySwing( "b_attack2", 0, true, SecondaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( windup is { } remaining && remaining <= 0 && (Holder is not PlayerController || !Input.Down( throwing ? "attack2" : "attack1" )) )
		{
			windup = null;
			ReleaseSwing( throwing );
		}
		if ( release is not { } time || time > 0 ) return;
		release = null;
		if ( IsHeld ) Launch( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 direction )
	{
		if ( GameObject.IsDestroyed || !IsActive || Inventory is not { } inventory || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		if ( GameObject.PrefabInstanceSource is not { Length: > 0 } source ) return;
		var pickup = GameObject.GetPrefab( source );
		if ( !pickup.IsValid() ) return;
		float radius = Holder is PlayerController player ? player.BodyRadius : ThrowRadius;
		var projectile = new GameObject( true, $"Thrown {DisplayName}" ) { WorldPosition = ThrowOrigin( direction, radius ) };
		var renderer = projectile.AddComponent<ModelRenderer>();
		renderer.Model = FlightModel;
		CreateProjectile( projectile ).Launch( this, Attacker, pickup, direction );
		inventory.Remove( this );
		if ( GameObject.IsDestroyed ) projectile.NetworkSpawn();
		else projectile.Destroy();
	}

	protected override void OnHolstered()
	{
		release = windup = null;
		base.OnHolstered();
	}
}
