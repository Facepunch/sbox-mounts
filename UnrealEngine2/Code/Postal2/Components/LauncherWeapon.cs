using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class LauncherWeapon : RocketLauncher
{
	[Property] public GameObject CatProjectile { get; set; }
	[Property] public GameObject CatSeeker { get; set; }
	[Property] public GameObject TraditionalCatSeeker { get; set; }
	[Property] public GameObject Projectile { get; set; }
	[Property] public SoundPointComponent FuelingSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool fueling { get; set; }

	[Property] public int InitialCost { get; set; }
	[Property] public float FuelRate { get; set; }
	[Property] public float ChargeModifier { get; set; }
	[Property] public float MaxCharge { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public GameObject Seeker { get; set; }

	[Property] public int SeekerFuelMultiplier { get; set; }
	[Property] public GameObject TraditionalSeeker { get; set; }
	[Property] public SoundEvent TraditionalSound { get; set; }
	[Property] public SoundEvent ModernSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool rightSeeking { get; set; }
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };

	sealed class Charge
	{
		public string Input;
		public TimeSince Started;
		public TimeUntil Cooldown;
		public TimeUntil? Release;
		public int Initial, Spent;
		public float Duration;
		public bool Alternate, Fueling, Seeking;
		public (GameObject Target, Vector3 Point) Lock;
	}

	readonly Charge left = new(), right = new();
	protected override bool CanAttachCat => right.Spent == 0 && right.Cooldown <= 0;
	bool traditional, secondaryDown;
	int taps;

	public override bool CanPrimaryAttack() => (Powered ? left : right).Input is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => right.Input is null && HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => Begin( Powered, false, "attack1" );
	public override void SecondaryAttack() => Begin( false, !Powered, "attack2" );

	void Begin( bool offhand, bool alternate, string input )
	{
		if ( !offhand )
		{
			taps = 0;
			secondaryDown = false;
		}
		(offhand ? left : right).Input = input;
		var model = offhand ? LeftView : WeaponModel;
		model?.Renderer?.Animation.Parameters.TrySet( "charge_playback", Ammo1 > InitialCost ? 1f : 0f );
		model?.Renderer?.Animation.Parameters.TryTrigger( alternate ? "b_attack2" : "b_attack" );
		StartFueling( offhand, alternate );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StartFueling( bool offhand, bool alternate )
	{
		var shot = offhand ? left : right;
		if ( !IsActive || (offhand && !Powered) || (alternate && (Powered || offhand)) || shot.Spent > 0 || shot.Cooldown > 0 || Ammo1 <= 0 ) return;
		shot.Initial = Math.Min( Ammo1, InitialCost );
		if ( !TakePrimaryAmmo( shot.Initial ) ) return;
		shot.Spent = shot.Initial;
		shot.Alternate = alternate;
		if ( !left.Seeking && !right.Seeking ) ClearTarget();
		shot.Duration = 0;
		shot.Started = 0;
		shot.Fueling = Ammo1 > 0;
	}

	protected override void Think()
	{
		ProcessInput( left, true );
		ProcessInput( right, false );
	}

	void ProcessInput( Charge shot, bool offhand )
	{
		if ( shot.Input is null ) return;
		var model = offhand ? LeftView : WeaponModel;
		if ( Holder is PlayerController && Input.Down( shot.Input ) && (!offhand || Powered) )
		{
			if ( Ammo1 == 0 ) model?.Renderer?.Animation.Parameters.TrySet( "charge_playback", 0f );
			if ( !offhand && !Powered && shot.Input == "attack1" && rightSeeking )
			{
				bool down = Input.Down( "attack2" );
				if ( secondaryDown && !down && ++taps == 2 )
				{
					taps = 0;
					SwitchSeeker();
				}
				secondaryDown = down;
			}
			return;
		}
		shot.Input = null;
		model?.Renderer?.Animation.Parameters.TryTrigger( "release_charge" );
		(model as FirearmView)?.PlayMuzzleFlash();
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !Powered ) SetNextFire( PrimaryDelay );
		else if ( offhand ) SetNextPrimaryFire( PrimaryDelay );
		else SetNextSecondaryFire( PrimaryDelay );
		Release( offhand );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SwitchSeeker()
	{
		if ( !IsActive || Powered || !right.Seeking || right.Release.HasValue ) return;
		traditional = !traditional;
		PlaySwitchSound( traditional );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitchSound( bool classic )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( classic ? TraditionalSound : ModernSound );
	}

	void Fuel( Charge shot )
	{
		if ( !shot.Fueling ) return;
		float elapsed = Math.Min( shot.Started, MaxCharge );
		int cost = Math.Min( Ammo1, (int)(elapsed * FuelRate) - (shot.Spent - shot.Initial) );
		if ( cost > 0 && TakePrimaryAmmo( cost ) ) shot.Spent += cost;
		shot.Duration = Ammo1 > 0 ? elapsed : (shot.Spent - shot.Initial) / FuelRate;
		shot.Fueling = Ammo1 > 0 && elapsed < MaxCharge;
		if ( !shot.Alternate && shot.Duration >= MaxCharge && Ammo1 > 0 )
		{
			shot.Seeking = true;
			PlaySeekerSound();
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release( bool offhand )
	{
		var shot = offhand ? left : right;
		if ( !IsActive || shot.Spent == 0 || shot.Release.HasValue ) return;
		Fuel( shot );
		shot.Fueling = false;
		if ( shot.Seeking )
		{
			Track( AimRay.Forward );
			shot.Lock = CurrentLock;
		}
		shot.Cooldown = PrimaryDelay;
		shot.Release = ReleaseDelay;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && IsActive )
		{
			UpdateShot( left, true );
			UpdateShot( right, false );
			rightSeeking = right.Seeking && !right.Release.HasValue;
			if ( rightSeeking || (left.Seeking && !left.Release.HasValue) ) Track( AimRay.Forward );
			else ShowLock = false;
			fueling = left.Fueling || right.Fueling;
		}
		FuelingSound.Enabled = !Application.IsDedicatedServer && IsActive && fueling;
	}

	void UpdateShot( Charge shot, bool offhand )
	{
		if ( shot.Spent == 0 ) return;
		if ( shot.Release is not { } remaining )
		{
			Fuel( shot );
			return;
		}
		if ( remaining > 0 ) return;
		var prefab = shot.Seeking ? (!offhand && traditional ? TraditionalSeeker : Seeker) : Projectile;
		bool rider = !offhand && CatAttached;
		if ( rider )
			prefab = shot.Seeking ? (traditional ? TraditionalCatSeeker : CatSeeker) : CatProjectile;
		if ( !LaunchRocket( prefab, AimRay.Forward, shot.Duration * ChargeModifier * (shot.Seeking ? SeekerFuelMultiplier : 1), offhand, shot.Lock ) )
			Attacker.GetComponent<BaseInventoryComponent>()?.GiveAmmo( PrimaryAmmoType, shot.Spent );
		else if ( rider )
		{
			CatShotsLeft = 0;
			PlayCatSound();
		}
		Reset( shot );
	}

	static void Reset( Charge shot )
	{
		shot.Release = null;
		shot.Spent = 0;
		shot.Fueling = shot.Seeking = false;
		shot.Lock = default;
	}

	protected override void OnHolstered()
	{
		left.Input = right.Input = null;
		Reset( left );
		Reset( right );
		if ( Networking.IsHost ) rightSeeking = fueling = false;
		FuelingSound.Enabled = false;
		base.OnHolstered();
	}
}
