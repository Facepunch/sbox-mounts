namespace IWEngine.ModernWarfare2;

/// <summary>Grenades. Holding the trigger pulls the pin, letting go throws it.</summary>
[Title( "Modern Warfare 2 Grenade" ), Category( "Modern Warfare 2" ), Icon( "egg" )]
public sealed class Throwable : Held
{
	const string Trigger = "attack1";
	const float HandReach = 16;

	/// <summary>Everyone sees the arm that's ready to throw.</summary>
	[Sync] bool IsPulled { get; set; }

	TimeSince _sincePin, _sinceLetGo;
	bool _letsGo, _tossed, _shows;
	SkinnedModelRenderer _body;

	/// <summary>What to go back to after this one, for those who only wanted to throw, and the key that does it.</summary>
	Held _back;
	string _key;

	/// <summary>Pull the pin right away, throw when the key is let go of, and take back what was in the hands before.</summary>
	internal void ThrowQuickly( Held back, string key ) => (_back, _key) = (back, key);
	bool Holds => _key is null ? Input.Down( Trigger ) : Input.Keyboard.Down( _key );

	internal bool IsBusy => IsPulled || _letsGo;
	/// <summary>The pin is out, but whoever takes a gun again keeps the grenade.</summary>
	internal bool CanCancel => IsPulled && !_letsGo;
	internal Held Back => _back;
	/// <summary>Only these go off after some time that begins in the hand.</summary>
	bool Cooks => GunName == GunKind.Frag;
	float _cooked;
	/// <summary>A telephone or a small computer that calls for something, and smoke that shows where it should go.</summary>
	internal bool IsDevice => GunKind.IsDevice( GunName );
	internal bool IsMarker => GunKind.IsMarker( GunName );
	const float DeviceTime = 0.6f;
	TimeSince? _sinceUse;
	bool _used;
	internal bool IsCharge => GunName is GunKind.C4 or GunKind.Claymore;
	/// <summary>What sets off C4 is held in the other hand.</summary>
	const string Detonator = "attack2", DetonatorSound = "weap_c4detpack_trigger_plr";
	const float DetonateTime = 0.6f;
	TimeUntil? _putsAway;
	private protected override bool CanSwing => !IsBusy;

	internal override void Configure( GunKind kind )
	{
		var gun = kind.Weapon;
		GunName = gun.Name;
		DisplayName = kind.Title;
		UsesAmmo = true;
		UsesClips = AutoReload = PrimaryAutomatic = false;
		ClipMaxSize = 0;
		StartingAmmo = Math.Max( 1, gun.StartAmmo );
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		DeployTime = gun.RaiseTime;
		(HoldType, PreferredSlot) = ("holditem", 4);
	}

	// Doesn't shoot, so what guns do every frame isn't for it
	protected override void OnControl()
	{
		if ( Kind is not { } kind || !Owner.IsValid() ) return;
		if ( _putsAway is { } done )
		{
			if ( !done ) return;
			_putsAway = null;
			if ( HasPrimaryAmmo() ) return;
			Inventory?.SwitchToBest();
			DestroyGameObject();
			return;
		}
		if ( IsDevice )
		{
			TendDevice( kind );
			return;
		}
		if ( GunName == GunKind.C4 && !IsBusy && !IsKnifing && !Match.IsFrozen && (Input.Pressed( Detonator ) || !HasPrimaryAmmo() && Input.Pressed( Trigger )) )
		{
			_putsAway = DetonateTime;
			View?.Act( GunAction.Detonate );
			Sounds?.PlayFlat( DetonatorSound );
			Detonate();
			return;
		}
		if ( _letsGo ) Finish( kind );
		else if ( IsPulled ) Wait( kind );
		else
		{
			ReadKnifeKey();
			if ( IsKnifing || Match.IsFrozen || HandsFull || _key is null && !Input.Pressed( Trigger ) || !CanPrimaryAttack() ) return;
			IsPulled = true;
			_sincePin = 0;
			View?.Act( GunAction.Pull );
			Sounds?.PlayFlat( kind.Weapon.PullSound );
		}
	}

	/// <summary>It gets used as soon as it's out, and stays for as long as it's needed.</summary>
	void TendDevice( GunKind kind )
	{
		if ( _sinceUse is not { } since )
		{
			if ( !CanPrimaryAttack() ) return;
			_sinceUse = 0;
			View?.Act( GunAction.Fire );
			Sounds?.PlayFlat( kind.Weapon.FireSoundPlayer ?? kind.Weapon.FireSound );
			return;
		}
		if ( since < DeviceTime || Match.Current is not { } match ) return;
		if ( !_used )
		{
			_used = true;
			match.UseDevice();
			_sinceUse = 0;
			return;
		}
		if ( match.NeedsDevice ) return;
		match.TakeBack( this );
		Drop();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Drop()
	{
		if ( Inventory is { } bag ) bag.Remove( this );
		else DestroyGameObject();
	}

	void Wait( GunKind kind )
	{
		if ( _sincePin < kind.Weapon.HoldTime ) return;
		_cooked = Cooks ? MathF.Min( _sincePin - kind.Weapon.HoldTime, kind.Weapon.FuseTime ) : 0;
		if ( Holds && !(Cooks && _cooked >= kind.Weapon.FuseTime) ) return;
		IsPulled = false;
		_letsGo = true;
		_tossed = false;
		_sinceLetGo = 0;
		View?.Act( GunAction.Fire );
		ShowThrow();
	}

	/// <summary>How many there are.</summary>
	internal int Left => Inventory is { } bag && PrimaryAmmoType is { } ammo ? bag.GetAmmo( ammo ) : 0;

	void Finish( GunKind kind )
	{
		if ( !_tossed && _sinceLetGo >= kind.Weapon.FireDelay )
		{
			_tossed = true;
			Toss( Owner.EyeTransform.Forward, _cooked );
		}
		if ( !_tossed || _sinceLetGo < kind.Weapon.FireTime ) return;
		_letsGo = false;
		var back = _back;
		(_back, _key) = (null, null);
		if ( back.IsValid() && back.Owner == Owner )
		{
			bool empty = !HasPrimaryAmmo();
			Inventory?.Switch( back );
			if ( empty ) DestroyGameObject();
			return;
		}
		// The last block still has to be set off
		if ( HasPrimaryAmmo() || kind.Id == GunKind.C4 )
		{
			View?.Return();
			SetNextPrimaryFire( kind.Weapon.RaiseTime );
			return;
		}
		if ( IsMarker && Match.Current is { } match ) match.TakeBack( this );
		else Inventory?.SwitchToBest();
		DestroyGameObject();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Toss( Vector3 way, float cooked )
	{
		if ( Kind is not { } kind || !Owner.IsValid() || way.IsNearlyZero() || !TakePrimaryAmmo( 1 ) ) return;
		way = way.Normal;
		var eye = Owner.EyeTransform.Position;
		if ( GunName == GunKind.Flare )
		{
			Match.Current?.PutMark( Owner );
			return;
		}
		if ( kind.IsCharge )
		{
			Charge.Put( Scene, kind, Owner.GameObject, eye, way );
			return;
		}
		var hand = Scene.Trace.Ray( eye, eye + way * HandReach ).Radius( 3 ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "playerclip" ).Run().EndPosition;
		Grenade.Throw( Scene, kind, Owner.GameObject, hand, way * kind.Weapon.ProjectileSpeed + Vector3.Up * kind.Weapon.ProjectileLift, Cooks ? cooked : 0 );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Detonate()
	{
		if ( !Owner.IsValid() ) return;
		foreach ( var charge in Charge.Of( Scene, Match.FighterOf( Owner.GameObject ), GunKind.C4 ).ToArray() ) charge.Trigger( 0.1f );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowThrow()
	{
		_shows = true;
		if ( !Owner.IsValid() || Kind is not { } kind ) return;
		Replay.Shoots( Owner.GameObject );
		Owner.GetComponent<SoldierBody>()?.Shoot();
		if ( IsLocal )
		{
			Replay.Hears( Mount, kind.Weapon.FireSound, Owner.WorldPosition + Vector3.Up * 50 );
			Sounds?.PlayFlat( kind.Weapon.FireSound );
		}
		else Sounds?.Play( kind.Weapon.FireSound, Owner.GameObject, Vector3.Up * 50 );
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
		(_back, _key) = (null, null);
		_letsGo = false;
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( Kind is { } kind ) Crosshair.Draw( Mount, painter, crosshair, kind.Reticle, 0, Scene.Camera );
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
