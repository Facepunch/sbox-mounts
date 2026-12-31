namespace IWEngine.WorldAtWar;

// What the arms do: shoot, reload, stab, throw and help
public sealed partial class SurvivorBody
{
	const float GestureBlend = 0.12f, ShotLength = 0.3f;
	const int PumpClass = 3, LightClass = 2;

	Gesture _gesture;
	float _gestureTime, _gestureLength, _gestureWeight;
	bool _gesturing;
	TimeSince _sinceShot = 10;

	/// <summary>Which of three gestures goes with how the player stands.</summary>
	int Low => _stance switch { Stance.Prone => 2, Stance.Crouched => 1, _ => 0 };

	static bool IsReload( Gesture gesture ) => gesture is >= Gesture.Reload and <= Gesture.ProneLightReload or Gesture.DownReload;
	static bool IsHelp( Gesture gesture ) => gesture is >= Gesture.Help and <= Gesture.ProneHelp;

	void Act()
	{
		// Our own guns say when they shoot; others are only known to be used by the one who has them
		if ( !IsProxy && _weapon.IsValid() && _weapon is not Held && Input.Pressed( "attack1" ) || _weapon is Held { IsRunning: true } && _sinceShot > ShotLength / 2 ) Shoot();
		if ( ZombiesMode.IsHelping( _player ) ) Keep( Gesture.Help + Low );
		else if ( _weapon.IsValid() && _weapon.IsReloading && _hold is not (Hold.Hands or Hold.Grenade) )
			Keep( _stance == Stance.Down ? Gesture.DownReload : (_hold == Hold.Rifle && (_weapon as Gun)?.Kind?.Weapon.Class == LightClass ? Gesture.LightReload : Gesture.Reload) + Low, _weapon.IncrementalReloading ? 0 : _weapon.ReloadTime );
		// Only guns that shoot by themselves stop in the middle of it
		else if ( _gesturing && (IsReload( _gesture ) || IsHelp( _gesture ) || _gestureTime >= _gestureLength || _gesture <= Gesture.ProneFire && _hold == Hold.Rifle && _sinceShot > ShotLength) ) _gesturing = false;
		// The arms swing along with a sprint
		if ( _pose == Pose.Sprint && !IsReload( _gesture ) ) _gesturing = false;

		_gestureTime += Time.Delta;
		_gestureWeight = _gestureWeight.Approach( _gesturing ? 1 : 0, Time.Delta / GestureBlend );
		if ( _clips.Gestures.TryGetValue( _gesture, out var clip ) ) Set( SoldierGraph.Gesture, clip, _gestureLength > 0 ? _gestureTime / _gestureLength * clip.Duration : 0 );
		_body.Animation.Parameters.Set( SoldierGraph.GestureWeight, _gestureWeight );
	}

	/// <summary>Do something for as long as this gets called.</summary>
	void Keep( Gesture gesture, float length = 0 )
	{
		if ( !_gesturing || _gesture != gesture )
		{
			// From where the arms are already, for someone who crouches in the middle of it
			bool goesOn = _gesturing && (IsReload( gesture ) && IsReload( _gesture ) || IsHelp( gesture ) && IsHelp( _gesture ));
			Gesticulate( gesture, length, goesOn );
		}
		else if ( _gestureTime >= _gestureLength )
			// Rounds that go in one by one take as long as they take
			_gestureTime = length > 0 ? _gestureLength : _gestureLength * 0.4f;
	}

	/// <summary>Shoot, or throw.</summary>
	internal void Shoot()
	{
		if ( !IsShown ) return;
		_sinceShot = 0;
		if ( _stance == Stance.Down )
		{
			Gesticulate( Gesture.DownFire );
			return;
		}
		// The game keeps the arms still for those who shoot while they run
		if ( _moves && _stance == Stance.Standing && _hold != Hold.Grenade ) return;
		var first = Gesture.Fire;
		if ( _hold == Hold.Rifle && _weapon is Gun { Kind.Weapon: { } gun } held ) first = gun.Class == PumpClass ? Gesture.PumpFire : gun.BoltAction ? Gesture.BoltFire : held.PrimaryAutomatic ? Gesture.Fire : Gesture.SingleFire;
		Gesticulate( first + Low );
	}

	internal void Slash()
	{
		if ( IsShown ) Gesticulate( _stance == Stance.Down ? Gesture.DownStrike : Gesture.Strike + Low );
	}

	GameObject _bottle;
	TimeUntil _drunk;

	/// <summary>Drink something, with the bottle in hand instead of the weapon. Nothing takes it away again.</summary>
	internal async void Drink( string bottle, float length )
	{
		_drunk = length;
		if ( bottle is null )
		{
			if ( _gesture == Gesture.Drink ) _gesturing = false;
			return;
		}
		if ( !IsShown ) return;
		Gesticulate( Gesture.Drink, length );
		if ( await PreparedModel.LoadAsync( bottle ) is not { IsValid: true, IsError: false } model || !this.IsValid() || _drunk ) return;
		_bottle?.Destroy();
		_bottle = new GameObject( _body.GameObject, true, "Bottle" );
		_bottle.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_bottle.AddComponent<ModelRenderer>().Model = model;
	}

	void HoldBottle()
	{
		if ( !_bottle.IsValid() ) return;
		if ( _drunk || _stance == Stance.Down )
		{
			_bottle.Destroy();
			_bottle = null;
		}
		else if ( _body.TryGetBoneTransform( HandBone, out var grip ) ) _bottle.WorldTransform = grip.WithScale( 1 );
	}

	/// <param name="length">How long to take, or 0 for as long as the animation is.</param>
	/// <param name="goOn">From where the arms are already.</param>
	void Gesticulate( Gesture gesture, float length = 0, bool goOn = false )
	{
		if ( !_clips.Gestures.TryGetValue( gesture, out var clip ) ) return;
		float done = goOn && _gestureLength > 0 ? _gestureTime / _gestureLength : 0;
		_gesture = gesture;
		_gestureLength = length > 0 ? length : clip.Duration;
		_gestureTime = done * _gestureLength;
		_gesturing = true;
	}
}
