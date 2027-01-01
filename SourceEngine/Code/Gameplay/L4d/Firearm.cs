using System;

namespace Source1.L4d;

internal interface ISlugAmmo
{
	float? SlugDamage { get; }
}

internal class WeaponData : SourceModelWeaponData
{
	public string CasingEffect { get; init; }
	public string FirstPersonFlash { get; init; }
	public float Standing { get; }
	public float Crouching { get; }
	public float Airborne { get; }
	public float Moving { get; }
	public float MaxSpeed { get; }
	public float PerShot { get; }
	public float MaxSpread { get; }
	public float Decay { get; }
	public Vector2 PelletScatter { get; }
	public float VerticalPunch { get; }

	readonly IReadOnlyDictionary<string, string> _survivorArms;

	internal override string HandsFor( Model wearer )
	{
		var survivor = System.IO.Path.GetFileName( wearer?.Name ) switch
		{
			"survivor_teenangst.mdl.vmdl" => "TeenGirl",
			"survivor_manager.mdl.vmdl" => "Manager",
			"survivor_biker.mdl.vmdl" => "Biker",
			"survivor_namvet.mdl.vmdl" => "NamVet",
			"survivor_coach.mdl.vmdl" => "Coach",
			"survivor_mechanic.mdl.vmdl" => "Mechanic",
			"survivor_producer.mdl.vmdl" => "Producer",
			"survivor_gambler.mdl.vmdl" => "Gambler",
			_ => null
		};
		return survivor is null ? SeparateHandsModel : _survivorArms?.GetValueOrDefault( survivor ) ?? SeparateHandsModel;
	}

	public WeaponData( VmtParameters script, IReadOnlyDictionary<string, string> survivorArms, string defaultSurvivor = "NamVet" )
	{
		_survivorArms = survivorArms;

		SeparateHandsModel = survivorArms?.GetValueOrDefault( defaultSurvivor );
		Standing = script.Float( "MinStandingSpread" );
		Crouching = script.Float( "MinDuckingSpread" );
		Airborne = script.Float( "MinInAirSpread" );
		Moving = script.Float( "MaxMovementSpread" );
		MaxSpeed = script.Float( "MaxPlayerSpeed", 250 );
		PerShot = script.Float( "SpreadPerShot" );
		MaxSpread = script.Float( "MaxSpread" );
		Decay = script.Float( "SpreadDecay" );
		PelletScatter = new( script.Float( "PelletScatterYaw" ), script.Float( "PelletScatterPitch" ) );
		VerticalPunch = script.Float( "VerticalPunch" );
		if ( script.Float( "ReloadDuration" ) is > 0 and var insert ) ShellInsertTime = insert;
	}
}

public class Firearm : BulletWeapon
{
	protected override bool AutoReloadWithHeldTrigger => string.Equals( Setup.WeaponType, "pistol", StringComparison.OrdinalIgnoreCase );

	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<SurvivorShove>().Swing();

	float _lastSpread;
	TimeSince _sinceShot;
	bool _emptyTube, _heldThroughChamber;
	bool _queuedReloadShot;
	TimeUntil _reloadClosing;
	internal float ReloadInterruptDelay { get; set; }
	[Property] public bool StowWhenEmpty { get; set; }

	internal virtual string WorldShellAttachment => "shell";

	internal override bool PerPelletTracers => true;

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		if ( WeaponModel is ViewModel view )
			view.QueueParticle( "weapon_tracers", ViewMuzzleAttachment, end );
		else
			MountedEffects.Spawn( "weapon_tracers", new Transform( start ), MountContent.OfWeapon( this ), end );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer || WeaponModel is not WeaponWorldModel world ) return;
		var casing = (Setup.Data as WeaponData)?.CasingEffect ?? Setup.Data?.PrimaryAmmo switch
		{
			"AMMO_TYPE_PISTOL" or "AMMO_TYPE_SMG" => "weapon_shell_casing_9mm",
			"AMMO_TYPE_ASSAULTRIFLE" or "AMMO_TYPE_HUNTINGRIFLE" => "weapon_shell_casing_rifle",
			"AMMO_TYPE_BUCKSHOT" => "weapon_shell_casing_shotgun",
			_ => null
		};
		if ( casing is not null && world.Renderer.GetAttachment( WorldShellAttachment ) is { } port )
			MountedEffects.Spawn( casing, port, MountContent.OfWeapon( this ) );
	}

	internal override void OnViewModelSequenceEvent( ViewModel model, SourceModelSequenceData.Event e )
	{
		if ( e.Name != "AE_CL_CREATE_PARTICLE_BRASS" || string.IsNullOrWhiteSpace( e.Options ) ) return;
		var args = e.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		var attachment = args.Length >= 3 ? args[2] : args.Length == 2 ? args[1] : "shell";
		model.QueueParticle( args[0], attachment );
	}

	protected override void OnReloadStarted()
	{
		_reloadClosing = 0;
		_emptyTube = Clip1 == 0 && Setup.EmptyTubeReadyTime > 0;
		_heldThroughChamber = false;
		base.OnReloadStarted();
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( ReloadInterruptDelay > 0 && IncrementalReloading && !_emptyTube )
			_reloadClosing = ReloadFinishDuration;
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		if ( IsProxy || !_emptyTube || Clip1 <= 0 ) return;
		DelayPrimaryFire( Setup.EmptyTubeReadyTime );
		_heldThroughChamber = Input.Down( "attack1" );
	}

	protected override bool WantsReload() => base.WantsReload()
		|| (IncrementalReloading && AutoReload && Clip1 == 0 && NextPrimaryFire <= 0 && NextSecondaryFire <= 0
			&& !Input.Down( "attack1" ) && !Input.Down( "attack2" ));

	protected override bool WantsPrimaryAttack()
	{
		_heldThroughChamber &= Input.Down( "attack1" );
		if ( _reloadClosing > 0 && base.WantsPrimaryAttack() )
		{
			// The last shell is credited before the closing animation can be interrupted.
			_reloadClosing = 0;
			_queuedReloadShot = true;
			DelayPrimaryFire( ReloadInterruptDelay );
			return false;
		}
		return _queuedReloadShot || _heldThroughChamber || base.WantsPrimaryAttack();
	}

	protected override void Think()
	{
		base.Think();
		if ( StowWhenEmpty ) UpdateEmptyViewModel();
		if ( ReloadInterruptDelay <= 0 || !IncrementalReloading || !IsReloading || !CanCancelReload
			|| _emptyTube || _queuedReloadShot || Clip1 <= 0 || !WantsPrimaryAttack() ) return;

		// A tap during a loaded shotgun reload commits one shot after the interruption.
		_queuedReloadShot = true;
		DelayPrimaryFire( ReloadInterruptDelay );
	}

	void UpdateEmptyViewModel()
	{
		// An exhausted weapon stays in inventory with its viewmodel stowed until resupplied.
		if ( !IsActive || !HasOwner || !ViewModel.IsValid() ) return;
		var show = !ShouldAvoid;
		if ( ViewModel.Enabled == show ) return;
		if ( !show && WeaponModel is ViewModel view && !view.TryFinishShotEffects() ) return;
		ViewModel.Enabled = show;
		if ( show )
		{
			ViewModel.GetComponentInChildren<BaseWeaponModel>()?.OnDeploy();
			SetNextFire( DeployTime );
		}
	}

	float _sightPose;

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( !IsZoomed && _sightPose == 0 ) return;
		_sightPose = _sightPose.Approach( IsZoomed ? 1 : 0, Time.Delta / (IsZoomed ? 0.3f : 0.1f) );
		body.Animation.Parameters.TrySet( "holdtype_pose", _sightPose );
	}

	protected override void OnHolstered()
	{
		_reloadClosing = 0;
		if ( _sightPose > 0 ) Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_pose", 0f );
		_sightPose = 0;
		_queuedReloadShot = false;
		base.OnHolstered();
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		StartingAmmo = MaxReserveAmmo;
		base.OnAdded( inventory );
	}

	public override Vector2 CurrentSpread
	{
		get
		{
			if ( Setup.Data is not WeaponData data || !Owner.IsValid() ) return base.CurrentSpread;
			return Vector2.One * RecoverSpread( MovementSpread( data ), _lastSpread, data.Decay, _sinceShot ) + data.PelletScatter;
		}
	}

	private protected virtual float MovementSpread( WeaponData data )
	{
		var stance = !Owner.IsOnGround ? data.Airborne : Owner.IsDucking ? data.Crouching : data.Standing;
		var speed = Math.Clamp( Owner.Velocity.WithZ( 0 ).Length / Math.Max( 1, data.MaxSpeed ), 0, 1 );
		var tongued = SmokerTongued.IsHeld( Owner.GameObject ) ? SmokerTongued.AccuracyPenalty : 0;
		return Math.Max( stance, speed * data.Moving ) + tongued;
	}

	private protected void AccumulateSpread( WeaponData data, float increase )
	{
		_lastSpread = Math.Min( data.MaxSpread, CurrentSpread.x - data.PelletScatter.x + increase );
		_sinceShot = 0;
	}

	protected virtual float RecoverSpread( float minimum, float previous, float decay, float elapsed ) =>
		Math.Max( minimum, previous - elapsed * decay );

	protected override bool UseSpreadDisk => true;

	protected override Vector2 PrepareVolley()
	{
		_queuedReloadShot = false;
		_heldThroughChamber = false;
		var cone = base.PrepareVolley();
		if ( Setup.Data is WeaponData data )
		{
			AccumulateSpread( data, data.PerShot );
			PunchPitch = new( -data.VerticalPunch, -data.VerticalPunch );
		}
		return cone;
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		if ( count > 1 && GetComponent<ISlugAmmo>()?.SlugDamage is { } damage )
			return Struck( [ShootBullet( Ballistics.Range, Ballistics.Radius, damage, Ballistics.Force, [DamageTags.Bullet] )], damage );

		return Struck( TraceVolley( count, spread, Ballistics.Damage, Setup.Data?.RangeModifier ?? 1 ), Ballistics.Damage );
	}

	/// <summary>Bullets that pass a Smoker's held tongue wear it through.</summary>
	SceneTraceResult[] Struck( SceneTraceResult[] hits, float damage )
	{
		foreach ( var hit in hits ) SmokerTongue.Shot( Scene, hit.StartPosition, hit.EndPosition, damage );
		return hits;
	}
}
