using System;

namespace Source1.L4d;

internal sealed class WeaponData : SourceModelWeaponData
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
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<SurvivorShove>().Swing();

	float _lastSpread;
	TimeSince _sinceShot;
	bool _emptyTube, _heldThroughChamber;

	internal virtual string WorldShellAttachment => "shell";

	internal override bool PerPelletTracers => true;

	protected override void DrawTracer( Vector3 start, Vector3 end ) =>
		MountedEffects.Spawn( "weapon_tracers", new Transform( start ), MountContent.OfWeapon( this ), end );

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
		model.EjectParticle( args[0], attachment );
	}

	protected override void OnReloadStarted()
	{
		_emptyTube = Clip1 == 0 && Setup.EmptyTubeReadyTime > 0;
		_heldThroughChamber = false;
		base.OnReloadStarted();
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		if ( IsProxy || !_emptyTube || Clip1 <= 0 ) return;
		DelayPrimaryFire( Setup.EmptyTubeReadyTime );
		_heldThroughChamber = Input.Down( "attack1" );
	}

	protected override bool WantsPrimaryAttack()
	{
		_heldThroughChamber &= Input.Down( "attack1" );
		return _heldThroughChamber || base.WantsPrimaryAttack();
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
			var stance = !Owner.IsOnGround ? data.Airborne : Owner.IsDucking ? data.Crouching : data.Standing;
			var speed = Math.Clamp( Owner.Velocity.WithZ( 0 ).Length / Math.Max( 1, data.MaxSpeed ), 0, 1 );
			var minimum = Math.Max( stance, speed * data.Moving );
			return Vector2.One * Math.Max( minimum, _lastSpread - _sinceShot * data.Decay ) + data.PelletScatter;
		}
	}

	protected override bool UseSpreadDisk => true;

	protected override Vector2 PrepareVolley()
	{
		_heldThroughChamber = false;
		var cone = base.PrepareVolley();
		if ( Setup.Data is WeaponData data )
		{
			_lastSpread = Math.Min( data.MaxSpread, CurrentSpread.x - data.PelletScatter.x + data.PerShot );
			_sinceShot = 0;
			PunchPitch = new( -data.VerticalPunch, -data.VerticalPunch );
		}
		return cone;
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread ) =>
		TraceVolley( count, spread, Ballistics.Damage, Setup.Data?.RangeModifier ?? 1 );
}
