using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GrenadeLauncher : CatWeapon
{
	[Property] public GameObject Round { get; set; }
	[Property] public GameObject CatRound { get; set; }
	[Property] public GameObject BouncingCatRound { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float TossZ { get; set; }
	[Property] public float OwnerVelocityScale { get; set; }
	[Property] public float EmptyCycle { get; set; }
	[Property] public float DualCycle { get; set; }
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };
	TimeUntil nextLaunch, nextLeftLaunch;
	TimeUntil? reloadGesture;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( reloadGesture is not { } due || due > 0 ) return;
		reloadGesture = null;
		if ( IsActive ) FinishShot( HasPrimaryAmmo() );
	}

	protected override void OnHolstered()
	{
		reloadGesture = null;
		base.OnHolstered();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void FinishShot( bool reload )
	{
		if ( !IsActive ) return;
		if ( reload ) PostWeaponEvent( WeaponEvents.Reload );
		else
		{
			WeaponModel?.Renderer?.Animation.Parameters.TrySet( "last_round", true );
			SetNextFire( 0 );
		}
	}

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	protected override bool WantsSecondaryAttack() => Powered ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override void PrimaryAttack() => FireRound( true, Powered );
	public override void SecondaryAttack() => FireRound( Powered, false );

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	void FireRound( bool impact, bool left )
	{
		if ( Powered )
		{
			if ( left ) SetNextPrimaryFire( DualCycle );
			else SetNextSecondaryFire( DualCycle );
			PlayDualShot( left );
		}
		else
		{
			SetNextFire( PrimaryDelay );
			WeaponModel?.Renderer?.Animation.Parameters.TrySet( "last_round", false );
			ShootEffects();
		}
		Launch( AimRay.Forward, impact, left );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayDualShot( bool left )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		PlayAttackSound();
		var model = left ? LeftView : WeaponModel;
		model?.Renderer?.Animation.Parameters.TryTrigger( "dual_attack" );
		model?.DoMuzzleEffect();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 aim, bool impact, bool left )
	{
		if ( !IsActive || (left && !Powered) || (!impact && Powered) || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		ref var next = ref (left ? ref nextLeftLaunch : ref nextLaunch);
		if ( next > 0 ) return;
		// Shoot1's skip-reload notify cues the holder when another shell is available.
		if ( !Powered ) reloadGesture = EmptyCycle;
		next = Powered ? DualCycle : PrimaryDelay;
		var rotation = Rotation.LookAt( aim );
		var origin = AimRay.Position + rotation * (left ? Offset.WithY( -Offset.y ) : Offset);
		bool cat = !left && CatAttached;
		if ( cat ) CatShotsLeft = 0;
		if ( !HasProjectileClearance( origin ) ) return;
		if ( !TakePrimaryAmmo() ) return;
		if ( !Powered && Ammo1 == 0 ) next = EmptyCycle;
		if ( cat )
		{
			var projectile = (impact ? CatRound : BouncingCatRound).Clone( origin, rotation );
			if ( impact )
			{
				var catRound = projectile.GetComponent<GrenadeCat>();
				// The standard M79 shell has no hand-grenade model on the cat.
				catRound.Payload.GetComponent<ModelRenderer>().Enabled = false;
				catRound.Arm( Attacker );
				catRound.Body.Velocity = rotation.Forward * (2000 * Units.InchesPerUnit);
			}
			else projectile.GetComponent<CatProjectile>().Launch( Attacker, (Holder as PlayerController)?.Velocity ?? Vector3.Zero, CatLauncher.FireMode.BouncyGrenade );
			projectile.NetworkSpawn();
			return;
		}
		var round = Round.Clone( origin, rotation );
		float speed = Holder is PlayerController owner ? Speed + System.MathF.Max( 0, Vector3.Dot( owner.Velocity, aim ) ) * OwnerVelocityScale : Speed * 0.5f;
		round.GetComponent<Grenade>().FireRound( Attacker, aim * speed + Vector3.Up * TossZ, impact );
		round.NetworkSpawn();
	}
}
