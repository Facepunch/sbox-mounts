namespace IWEngine.WorldAtWar;

/// <summary>Shows how the Pack-a-Punch takes a gun, works on it and hands it back, the way the game's script moves them.</summary>
[Hide]
public sealed class PackMachine : Component
{
	const float Middle = 35, Out = 25, TurnTime = 0.35f, Pause = 0.5f, SlideTime = 0.5f, FlagTime = 0.25f, FlagTurn = 179;
	/// <summary>The script takes the gun away a little before it's all the way in.</summary>
	const float GoneAt = Pause + 0.35f;
	const string Flames = "maps/zombie/fx_zombie_packapunch";

	/// <summary>The sign that asks to wait, or null.</summary>
	internal GameObject Flag { get; set; }

	ModelRenderer _gun;
	PackPhase _shown;
	TimeSince _since = 100;
	Transform _flagPlace;
	string _loading;
	Model _before, _after;
	SoundHandle _rollers, _clock;
	bool _slides;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static SoundLibrary Sounds => Mount?.Sounds;

	protected override void OnStart()
	{
		var shape = new GameObject( GameObject, true, "Gun" );
		shape.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_gun = shape.AddComponent<ModelRenderer>( false );
		if ( Flag.IsValid() ) _flagPlace = Flag.WorldTransform;
	}

	async Task Load( string gun )
	{
		_loading = gun;
		(_before, _after) = (null, null);
		if ( Mount is not { } mount || ZombiesMode.UpgradeNameOf( gun ) is not { } better ) return;
		var before = mount.GetGun( gun ) is { } kind ? await kind.LoadWorldAsync() : null;
		if ( this.IsValid() && _loading == gun ) _before = before;
		var after = mount.GetGun( better ) is { } other ? await other.LoadWorldAsync() : null;
		if ( this.IsValid() && _loading == gun ) _after = after;
	}

	protected override void OnUpdate()
	{
		if ( ZombiesMode.Current is not { } mode || !_gun.IsValid() ) return;
		if ( _shown != mode.Pack ) Begin( mode );
		var middle = WorldPosition + Vector3.Up * Middle;
		var turned = WorldRotation * Rotation.FromYaw( 90 );
		var front = middle - turned.Forward * Out;
		float since = _since;
		switch ( _shown )
		{
			case PackPhase.Working:
				if ( since >= Pause && !_slides )
				{
					_slides = true;
					Sounds?.PlayAt( "packa_weap_upgrade", middle );
				}
				Show( since < GoneAt ? _before : null, Vector3.Lerp( front, middle, (since - Pause) / SlideTime ), Rotation.Slerp( WorldRotation, turned * Rotation.FromYaw( 90 ), Math.Clamp( since / TurnTime, 0, 1 ) ) );
				break;
			case PackPhase.Offering:
				Show( _after, since < SlideTime ? Vector3.Lerp( middle, front, since / SlideTime ) : Vector3.Lerp( front, middle, (since - SlideTime) / ZombiesMode.PackOfferTime ), turned * Rotation.FromYaw( 90 ) );
				break;
			default:
				Show( null, middle, turned );
				break;
		}
		if ( Flag.IsValid() )
		{
			float up = _shown switch { PackPhase.Working => Math.Clamp( (since - Pause) / FlagTime, 0, 1 ), PackPhase.Offering => 1 - Math.Clamp( since / FlagTime, 0, 1 ), _ => 0 };
			Flag.WorldRotation = _flagPlace.Rotation * Rotation.FromPitch( FlagTurn * up );
		}
		bool runs = mode.HasPower && Active;
		if ( runs != _rollers is not null )
		{
			_rollers?.Stop( 0.5f );
			_rollers = runs ? Sounds?.Play( "packa_rollers_loop", GameObject, Vector3.Up * Middle ) : null;
		}
	}

	void Begin( ZombiesMode mode )
	{
		(_shown, _since, _slides) = (mode.Pack, 0, false);
		_clock?.Stop( 0.05f );
		_clock = null;
		var middle = WorldPosition + Vector3.Up * Middle;
		if ( _shown == PackPhase.Working )
		{
			_ = Load( mode.PackGun );
			Effects.Play( Scene, Flames, WorldPosition + new Vector3( 0, 1, 1 ), (WorldRotation * Rotation.FromYaw( 90 )).Forward );
		}
		else if ( _shown == PackPhase.Offering )
		{
			if ( _loading != mode.PackGun ) _ = Load( mode.PackGun );
			Sounds?.PlayAt( "packa_weap_ready", middle );
			_clock = Sounds?.Play( "ticktock_loop", GameObject, Vector3.Up * Middle );
		}
	}

	void Show( Model model, Vector3 at, Rotation turn )
	{
		_gun.Enabled = model.IsValid() && !model.IsError;
		if ( !_gun.Enabled ) return;
		if ( _gun.Model != model ) _gun.Model = model;
		(_gun.WorldPosition, _gun.WorldRotation) = (at, turn);
	}

	protected override void OnDisabled()
	{
		_rollers?.Stop();
		_clock?.Stop();
		(_rollers, _clock) = (null, null);
	}
}
