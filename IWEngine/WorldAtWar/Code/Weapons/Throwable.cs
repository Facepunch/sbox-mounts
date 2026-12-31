namespace WorldAtWar;

/// <summary>Grenades, Molotovs, Monkey Bombs and Bouncing Betties. Holding the trigger pulls the pin, letting go throws it or puts it down.</summary>
[Title( "World at War Grenade" ), Category( "World at War" ), Icon( "egg" )]
public sealed class Throwable : Held
{
	const string Trigger = "attack1";
	const float HandReach = 16, FuseSlack = 0.25f;
	/// <summary>The lighter goes on this long after it came out.</summary>
	const float LighterDelay = 0.6f;
	const string Lighter = "weapon/molotov/fx_molotov_lighter", Wick = "weapon/molotov/fx_molotov_wick";

	/// <summary>Everyone sees the arm that's ready to throw.</summary>
	[Sync] bool IsPulled { get; set; }

	TimeSince _sincePin, _sinceLetGo;
	bool _letsGo, _tossed, _lit, _shows;
	SkinnedModelRenderer _body;

	internal bool IsBusy => IsPulled || _letsGo || _holds is not null;
	private protected override bool CanSwing => !IsBusy && base.CanSwing;

	/// <summary>Set when it only comes out for one throw: whether to hold on to it, and what to go back to.</summary>
	Func<bool> _holds;
	Held _back;

	/// <summary>Throw one as soon as it's in the hands, and take back what was there before.</summary>
	internal void Hurry( Func<bool> holds, Held back ) => (_holds, _back) = (holds, back);

	bool HoldsOn => _holds is { } holds ? holds() : Input.Down( Trigger );

	internal override void Configure( GunKind kind )
	{
		var gun = kind.Weapon;
		GunName = gun.Name;
		DisplayName = kind.Title;
		UsesAmmo = true;
		UsesClips = AutoReload = PrimaryAutomatic = false;
		ClipMaxSize = 0;
		StartingAmmo = Math.Max( 1, gun.ClipSize );
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		DeployTime = gun.RaiseTime;
		(HoldType, PreferredSlot) = ("holditem", 4);
	}

	// Doesn't shoot, so what guns do every frame isn't for it
	protected override void OnControl()
	{
		if ( Kind is not { } kind || !Owner.IsValid() ) return;
		if ( _letsGo ) Finish( kind );
		else if ( IsPulled ) Wait( kind );
		else
		{
			if ( _holds is null )
			{
				ReadKnifeKey();
				if ( IsKnifing || !Input.Pressed( Trigger ) || !CanPrimaryAttack() ) return;
			}
			else if ( !HasPrimaryAmmo() || View is null )
			{
				if ( !HasPrimaryAmmo() ) GoBack();
				return;
			}
			IsPulled = true;
			_lit = false;
			_sincePin = 0;
			View?.Act( GunAction.Pull );
			if ( kind.Gear == Gear.Monkey ) Sounds?.PlayFlat( "monkey_raise_plr" );
		}
	}

	/// <summary>The part of the animation that's already over when it is just held doesn't count.</summary>
	static float HoldTimeOf( GunKind kind ) => kind.Clips.TryGetValue( GunAction.Pull, out var pull ) ? MathF.Max( 0.1f, kind.Weapon.HoldTime - pull.From * pull.Source.Duration ) : kind.Weapon.HoldTime;

	void Wait( GunKind kind )
	{
		if ( kind.Gear == Gear.Molotov && !_lit && _sincePin > LighterDelay )
		{
			_lit = true;
			if ( IsFirstPerson )
			{
				EffectSystem.PlayOn( Scene, Lighter, () => this.IsValid() && IsPulled ? View?.PlaceOf( "tag_fx" ) : null );
				EffectSystem.PlayOn( Scene, Wick, () => this.IsValid() && (IsPulled || _letsGo && !_tossed) ? View?.PlaceOf( "tag_flash" ) : null );
			}
		}
		float held = _sincePin - HoldTimeOf( kind ), left = kind.Weapon.Cooks ? kind.Weapon.FuseTime - MathF.Max( 0, held ) : kind.Weapon.FuseTime;
		if ( held < 0 || left > 0 && HoldsOn ) return;
		IsPulled = false;
		_letsGo = true;
		_tossed = false;
		_sinceLetGo = 0;
		_fuse = left;
		View?.Act( GunAction.Fire );
		ShowThrow();
	}

	float _fuse;

	void Finish( GunKind kind )
	{
		if ( !_tossed && _sinceLetGo >= kind.Weapon.FireDelay )
		{
			_tossed = true;
			Toss( Owner.EyeTransform.Forward, _fuse - _sinceLetGo );
		}
		if ( !_tossed || _sinceLetGo < MathF.Max( kind.Weapon.FireTime, kind.Clips[GunAction.Fire].Length ) ) return;
		_letsGo = false;
		if ( _holds is not null )
		{
			bool empty = !HasPrimaryAmmo();
			GoBack();
			if ( empty ) DestroyGameObject();
			return;
		}
		if ( HasPrimaryAmmo() )
		{
			View?.Return();
			SetNextPrimaryFire( kind.Weapon.RaiseTime );
			return;
		}
		Inventory?.SwitchToBest();
		DestroyGameObject();
	}

	void GoBack()
	{
		_holds = null;
		if ( _back.IsValid() ) Inventory?.Switch( _back );
		else Inventory?.SwitchToBest();
		_back = null;
	}

	/// <param name="fuse">Seconds that are left.</param>
	[Rpc.Host( NetFlags.OwnerOnly )]
	void Toss( Vector3 way, float fuse )
	{
		if ( Kind is not { } kind || !Owner.IsValid() || way.IsNearlyZero() || !TakePrimaryAmmo( 1 ) ) return;
		if ( kind.Gear == Gear.Betty )
		{
			BouncingBetty.Plant( Owner );
			return;
		}
		way = way.Normal;
		var gun = kind.Weapon;
		var eye = Owner.EyeTransform.Position;
		var hand = Scene.Trace.Ray( eye, eye + way * HandReach ).Radius( 3 ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "playerclip" ).Run().EndPosition;
		Grenade.Throw( Scene, kind, Owner.GameObject, hand, way * gun.ProjectileSpeed + Vector3.Up * gun.ProjectileLift, Math.Clamp( fuse, 0, gun.FuseTime + FuseSlack ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowThrow()
	{
		_shows = true;
		if ( Owner.IsValid() ) Owner.GetComponent<SurvivorBody>()?.Shoot();
		if ( Kind is not { } kind ) return;
		if ( IsLocal ) Sounds?.PlayFlat( kind.Weapon.FireSoundPlayer ?? kind.Weapon.FireSound );
		else if ( Owner.IsValid() ) Sounds?.Play( kind.Weapon.FireSound, Owner.GameObject, Vector3.Up * 50 );
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		_body = body;
		body.Animation.Parameters.TrySet( "b_charge", IsPulled );
		if ( _shows ) body.Animation.Parameters.TrySet( "b_attack", true );
		_shows = false;
	}

	/// <summary>Whatever comes into the hands next shouldn't be about to be thrown.</summary>
	void Relax()
	{
		if ( _body.IsValid() ) _body.Animation.Parameters.TrySet( "b_charge", false );
		_body = null;
		if ( !IsProxy ) IsPulled = false;
		_letsGo = false;
	}

	protected override void OnHolstered()
	{
		Relax();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		Relax();
		base.OnDestroy();
	}
}
