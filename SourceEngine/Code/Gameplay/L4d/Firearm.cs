using System;

namespace Source1.L4d;

internal sealed class WeaponData : SourceModelWeaponData
{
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

	public WeaponData( VmtParameters script )
	{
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
