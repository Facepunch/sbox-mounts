namespace IWEngine.CallOfDuty;

/// <summary>Grenades. Holding the trigger pulls the pin, letting go throws it.</summary>
[Title( "Call of Duty Grenade" ), Category( "Call of Duty" ), Icon( "egg" )]
public sealed class Throwable : Held
{
	const string Trigger = "attack1";
	const float HandReach = 16;

	/// <summary>Everyone sees the arm that's ready to throw.</summary>
	[Sync] bool IsPulled { get; set; }

	TimeSince _sincePin, _sinceLetGo;
	float _burnt;
	bool _letsGo, _tossed, _shows;
	SkinnedModelRenderer _body;

	internal bool IsBusy => IsPulled || _letsGo;
	private protected override bool CanStrike => !IsBusy && base.CanStrike;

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
		if ( Kind is not { } kind || !Owner.IsValid() || IsAway ) return;
		if ( _letsGo ) Finish( kind );
		else if ( IsPulled ) Wait( kind );
		else
		{
			ReadStrikeKey();
			if ( IsStriking || Match.IsFrozen || HandsFull || !Input.Pressed( Trigger ) || !CanPrimaryAttack() ) return;
			IsPulled = true;
			_sincePin = 0;
			View?.Act( GunAction.Pull );
			Sounds?.PlayFlat( kind.Weapon["pullbackSound"] );
		}
	}

	/// <summary>How long the fuse has burnt by now, for those where that begins in the hand.</summary>
	float Burnt( GunKind kind ) => kind.Weapon.Cooks ? MathF.Max( 0, _sincePin - kind.Weapon.HoldTime ) : 0;

	void Wait( GunKind kind )
	{
		if ( _sincePin < kind.Weapon.HoldTime || Input.Down( Trigger ) && Burnt( kind ) < kind.Weapon.FuseTime ) return;
		_burnt = Burnt( kind );
		IsPulled = false;
		_letsGo = true;
		_tossed = false;
		_sinceLetGo = 0;
		View?.Act( Clip1 <= 0 && kind.Clips.ContainsKey( GunAction.LastShot ) && Left <= 1 ? GunAction.LastShot : GunAction.Fire );
		ShowThrow();
	}

	/// <summary>How many there are.</summary>
	internal int Left => Inventory is { } bag && PrimaryAmmoType is { } ammo ? bag.GetAmmo( ammo ) : 0;

	void Finish( GunKind kind )
	{
		if ( !_tossed && _sinceLetGo >= kind.Weapon.FireDelay )
		{
			_tossed = true;
			Toss( Owner.EyeTransform.Forward, _burnt );
		}
		if ( !_tossed || _sinceLetGo < kind.Weapon.FireTime ) return;
		_letsGo = false;
		if ( HasPrimaryAmmo() )
		{
			View?.Return();
			SetNextPrimaryFire( kind.Weapon.RaiseTime );
			return;
		}
		Inventory?.SwitchToBest();
		DestroyGameObject();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Toss( Vector3 way, float burnt )
	{
		if ( Kind is not { } kind || !Owner.IsValid() || way.IsNearlyZero() || !TakePrimaryAmmo( 1 ) ) return;
		way = way.Normal;
		var eye = Owner.EyeTransform.Position;
		var hand = Scene.Trace.Ray( eye, eye + way * HandReach ).Radius( 3 ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "playerclip" ).Run().EndPosition;
		Grenade.Throw( Scene, kind, Owner.GameObject, hand, way * kind.Weapon.ProjectileSpeed + Vector3.Up * kind.Weapon.ProjectileLift, burnt );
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
			Replay.Hears( Mount, kind.Weapon["fireSound"], Owner.WorldPosition + Vector3.Up * 50 );
			Sounds?.PlayFlat( kind.Weapon["fireSound"] );
		}
		else Sounds?.Play( kind.Weapon["fireSound"], Owner.GameObject, Vector3.Up * 50 );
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
