namespace BlackOps2;

// Weapons that charge up, and those that run until they're too hot
public sealed partial class Gun
{
	/// <summary>How often those that run do something.</summary>
	internal const float StreamStep = 0.1f;
	const float MostHeat = 100;
	/// <summary>How long the trigger has to be held for each step up.</summary>
	const float ChargeTime = 0.5f;
	/// <summary>The Paralyzer carries those who fire it at the ground.</summary>
	const float LiftSpeed = 180, LiftPower = 1700, LiftAngle = -0.35f;

	[Sync] bool IsStreaming { get; set; }
	/// <summary>How strong the next shot is so far, or 0 when nobody holds the trigger.</summary>
	[Sync] int Charge { get; set; }

	TimeSince _sinceStream, _sinceCharge;
	bool _streams, _overheated;
	int _charged;
	SoundHandle _streamLoop, _chargeLoop;
	TimeUntil _nextFlash;

	/// <summary>How hot it is, up to 1.</summary>
	internal float Heat => _heat / MostHeat;
	float _heat;
	internal bool IsRunning => IsStreaming;
	internal bool HasClip => Kind is { Overheats: false };

	bool ReadCharge()
	{
		if ( !CanPrimaryAttack() )
		{
			Charge = 0;
			return false;
		}
		if ( !Input.Down( "attack1" ) ) return Charge > 0;
		if ( Charge == 0 ) _sinceCharge = 0;
		int most = Math.Clamp( ZombiesMode.HasFreeAmmo( Owner ) ? GunKind.MostCharge : Clip1, 1, GunKind.MostCharge );
		Charge = Math.Max( Charge, Math.Min( most, 1 + (int)(_sinceCharge / ChargeTime) ) );
		return false;
	}

	void FireSpecial( GunKind kind )
	{
		if ( kind.Overheats )
		{
			Run( kind );
			return;
		}
		int level = Math.Max( 1, Charge );
		Charge = 0;
		if ( !ZombiesMode.HasFreeAmmo( Owner ) && !TakePrimaryAmmo( Math.Min( level, Math.Max( 1, Clip1 ) ) ) )
		{
			_burst = 0;
			return;
		}
		PrimaryDelay = ShotDelay( kind ) * (Owns( Perk.DoubleTap ) ? Perks.DoubleTapDelay : 1);
		TendBurst( kind );
		SetNextPrimaryFire( PrimaryDelay );
		var aim = AimRay;
		ShootEffects();
		Cast( aim.Position, Scatter( aim.Forward, CurrentSpread ), level );
		TimeSinceShoot = 0;
		Kick( kind );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Cast( Vector3 from, Vector3 direction, int level )
	{
		if ( Kind is not { } kind || direction.IsNearlyZero() ) return;
		level = kind.Charges ? Math.Clamp( level, 1, GunKind.MostCharge ) : 1;
		Specials.Cast( kind.ChargedTo( level ), level, Attacker, GameObject, from, direction.Normal );
	}

	void Run( GunKind kind )
	{
		PrimaryDelay = StreamStep;
		SetNextPrimaryFire( StreamStep );
		_sinceStream = 0;
		IsStreaming = true;
		if ( !ZombiesMode.HasFreeAmmo( Owner ) ) _heat += kind.Weapon.HeatRate * StreamStep;
		if ( _heat >= MostHeat )
		{
			(_heat, _overheated) = (MostHeat, true);
			IsStreaming = false;
			Smoke();
		}
		var aim = AimRay;
		Blow( aim.Position, aim.Forward );
		Kick( kind );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Blow( Vector3 from, Vector3 direction )
	{
		if ( Kind is not { } kind || direction.IsNearlyZero() ) return;
		if ( kind.Special == Special.Slow ) Specials.Zap( kind, Attacker, GameObject, from, direction.Normal );
		else Specials.Suck( Attacker, GameObject, from, direction.Normal );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Smoke()
	{
		if ( Kind is not { } kind ) return;
		TimeSince since = 0;
		EffectSystem.PlayOn( Scene, "weapon/jet_gun/fx_jetgun_overheat", () => since < 3 ? MuzzleNow : null );
		Sounds?.PlayAt( Sounds.FirstOf( kind.Special == Special.Jet ? "wpn_jetgun_explo" : null, IsLocal ? "wpn_paralyzer_dryfire_plr" : "wpn_paralyzer_dryfire_npc" ), WorldPosition );
	}

	Transform? MuzzleNow => this.IsValid() && (IsFirstPerson ? ViewModel : WorldModel) is { IsValid: true } model && model.GetComponentInChildren<BaseWeaponModel>()?.MuzzleGameObject is { IsValid: true } muzzle ? muzzle.WorldTransform.WithScale( 1 ) : null;

	/// <summary>Rise when the Paralyzer pushes against the ground, for the one who has it.</summary>
	void Lift()
	{
		if ( !IsStreaming || Kind is not { Special: Special.Slow } || Owner.Body is not { } body || AimRay.Forward.z > LiftAngle ) return;
		var velocity = body.Velocity - AimRay.Forward * LiftPower * Time.Delta;
		body.Velocity = velocity.WithZ( MathF.Min( velocity.z, MathF.Max( LiftSpeed, body.Velocity.z ) ) );
		Owner.PreventGrounding( 0.1f );
	}

	/// <summary>Cool down, and show and play what goes on for as long as the trigger is held.</summary>
	void TendSpecial()
	{
		if ( Kind is not { Special: not Special.None } kind ) return;
		if ( IsLocal )
		{
			if ( _sinceStream > StreamStep * 2 || !IsHeld ) IsStreaming = false;
			if ( !IsStreaming && _heat > 0 ) _heat = MathF.Max( 0, _heat - kind.Weapon.CoolRate * Time.Delta );
			if ( _heat <= kind.Weapon.HeatEnd ) _overheated = false;
			if ( !IsHeld ) Charge = 0;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( kind.Overheats ) ShowStream( kind );
		else if ( kind.Charges ) ShowCharge( kind );
	}

	string StreamSound( GunKind kind, string part )
	{
		string who = IsLocal ? "plr" : "npc";
		if ( kind.Special == Special.Slow ) return $"wpn_paralyzer_fire_{part}_{who}";
		return Sounds?.FirstOf( $"wpn_jetgun_effect_{who}_{(part == "stop" ? "end" : part)}", $"wpn_jetgun_effect_plr_{(part == "stop" ? "end" : part)}" );
	}

	void ShowStream( GunKind kind )
	{
		if ( _streams != IsStreaming )
		{
			_streams = IsStreaming;
			_streamLoop?.Stop( 0.15f );
			_streamLoop = null;
			Sounds?.Play( StreamSound( kind, _streams ? "start" : "stop" ), GameObject, Vector3.Zero );
			if ( _streams )
			{
				_streamLoop = Sounds?.Play( StreamSound( kind, "loop" ), GameObject, Vector3.Zero );
				View?.Run();
			}
		}
		// Like the flash of a shot, it is made to come again and again
		if ( !_streams || !_nextFlash || IsFirstPerson && MuzzleNow is null ) return;
		_nextFlash = MathF.Max( kind.Weapon.FireTime, StreamStep );
		EffectSystem.PlayOn( Scene, IsFirstPerson ? kind.Weapon.ViewFlash : kind.Weapon.WorldFlash, () => this.IsValid() && IsStreaming ? MuzzleNow : null );
	}

	void ShowCharge( GunKind kind )
	{
		if ( _charged == Charge ) return;
		bool more = Charge > _charged;
		_charged = Charge;
		if ( more )
		{
			Sounds?.Play( $"wpn_{kind.Element}_charge_{Charge}", GameObject, Vector3.Zero );
			_chargeLoop ??= Sounds?.Play( $"wpn_{kind.Element}_charge_loop", GameObject, Vector3.Zero );
			// Brighter with every step
			EffectSystem.PlayOn( Scene, IsFirstPerson ? kind.Weapon.ViewFlash : kind.Weapon.WorldFlash, () => MuzzleNow );
		}
		if ( Charge > 0 ) return;
		_chargeLoop?.Stop( 0.1f );
		_chargeLoop = null;
	}

	void StopSpecial()
	{
		if ( IsLocal )
		{
			IsStreaming = false;
			Charge = 0;
		}
		_streams = false;
		_charged = 0;
		_streamLoop?.Stop( 0.1f );
		_chargeLoop?.Stop( 0.1f );
		_streamLoop = _chargeLoop = null;
	}
}
