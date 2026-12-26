namespace ModernWarfareTwo;

// Shows it again: the living and the dead are left out, and copies of them do what they did before
public sealed partial class Replay
{
	/// <summary>Like in the game's scripts: how long to wait after a death, and how long before it to begin. It ends as long after it as the wait took.</summary>
	const float Delay = 2, Before = 7, Least = 0.5f;
	const string Observer = "PlayerObserver";

	enum Part { Off, Waits, Plays }

	Part _part;
	Guid _killer, _victim;
	float _died, _at;
	int _next;
	readonly Dictionary<Guid, ReplayGhost> _ghosts = [];
	ReplayView _view;
	float _fov, _height;
	bool _released;
	Component _observer;
	readonly HashSet<ModelRenderer> _covered = [];

	/// <summary>Someone is dead and waits for it, or watches.</summary>
	internal bool IsBusy => _part != Part.Off;
	internal bool IsOn => _part == Part.Plays;
	/// <summary>Seconds until the shot that it's all about.</summary>
	internal float Left => MathF.Max( 0, _died - _at );
	internal ReplayView View => _view;
	/// <summary>Where the one who dies is, for as long as he lives.</summary>
	internal Vector3? VictimAt => _at < _died && _ghosts.TryGetValue( _victim, out var ghost ) && ghost.IsValid() && ghost.IsSeen ? ghost.WorldPosition : null;

	/// <summary>This player was killed, and will see how.</summary>
	internal void Begin( Guid victim, Guid killer )
	{
		End();
		if ( !Records || !_tracks.ContainsKey( killer ) ) return;
		(_part, _victim, _killer, _died, _released) = (Part.Waits, victim, killer, Time.Now, false);
	}

	void Step()
	{
		if ( _part == Part.Off ) return;
		var match = Match.Current;
		if ( !Match.IsRunning || Match.IsFrozen || Mount is not { IsMounted: true } || !Scene.Camera.IsValid() || Time.Now > _died + 0.5f && match.Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) )
		{
			End();
			return;
		}
		if ( _part == Part.Waits )
		{
			// Sandbox would bring them back as soon as they press these
			Input.SetAction( "attack1", false );
			Input.SetAction( "jump", false );
			// Whoever isn't there yet has time to get dressed
			foreach ( var track in _tracks.Values.Where( x => x.Look is not null ).ToArray() ) GhostOf( track );
			if ( Time.Now >= _died + Delay ) Play();
			return;
		}
		_at += Time.Delta;
		bool uses = match.WantsToSkip;
		if ( !uses ) _released = true;
		if ( uses && _released && Time.Delta > 0 )
		{
			var observer = _observer;
			End();
			Respawn( observer );
			return;
		}
		if ( _at >= _died + Delay - 0.05f )
		{
			End();
			return;
		}
		Hold();
		_own = true;
		try { Show(); }
		finally { _own = false; }
	}

	void Play()
	{
		// The killer may not have been there for all of it
		if ( !_tracks.TryGetValue( _killer, out var track ) || track.Samples.Count == 0 || _died - track.Samples[0].Time < Least )
		{
			End();
			return;
		}
		// The victim's own computer can be the only one that knows
		if ( _tracks.TryGetValue( _victim, out var own ) ) own.Died ??= _died;
		_at = MathF.Max( _died - Before, track.Samples[0].Time );
		_next = _moments.FindIndex( x => x.Time >= _at );
		if ( _next < 0 ) _next = _moments.Count;
		_part = Part.Plays;
		_fov = Scene.Camera.FieldOfView;
		_height = -1;
		Scene.Camera.RenderExcludeTags.Add( LiveTag );
		EffectSystem.Get( Scene )?.ClearAction();
		Hold();
	}

	/// <summary>Sandbox turns the camera around the body, and brings players back after a while. Both have to wait.</summary>
	void Hold()
	{
		foreach ( var observer in Scene.GetAllComponents<Component>().Where( x => x.GetType().Name == Observer && !x.IsProxy ).ToArray() )
		{
			observer.Enabled = false;
			_observer = observer;
		}
	}

	/// <summary>Sandbox asks the host to bring a player back once this clock of its own has gone on for long enough.</summary>
	static void Respawn( Component observer ) => SetClock( observer, 10 );

	/// <summary>What waits for a player to come back, if they are dead.</summary>
	internal static Component FindObserver( Scene scene ) => scene.GetAllComponents<Component>().FirstOrDefault( x => x.GetType().Name == Observer && !x.IsProxy );

	internal static void SetClock( Component observer, float seconds )
	{
		if ( observer.IsValid() ) Game.TypeLibrary.GetType( observer.GetType() )?.Fields.FirstOrDefault( x => x.Name == "timeSinceStarted" )?.SetValue( observer, (TimeSince)seconds );
	}

	internal void End()
	{
		if ( _part == Part.Off ) return;
		bool played = IsOn;
		_part = Part.Off;
		foreach ( var ghost in _ghosts.Values ) if ( ghost.IsValid() ) ghost.GameObject.Destroy();
		_ghosts.Clear();
		_view?.Remove();
		_view = null;
		if ( _observer.IsValid() ) _observer.Enabled = true;
		_observer = null;
		if ( !played ) return;
		foreach ( var body in _bodies.Keys ) if ( body.IsValid() ) body.Tags.Remove( LiveTag );
		foreach ( var loot in _covered ) if ( loot.IsValid() ) loot.Enabled = true;
		_covered.Clear();
		EffectSystem.Get( Scene )?.ClearAction();
		if ( !Scene.Camera.IsValid() ) return;
		Scene.Camera.RenderExcludeTags.Remove( LiveTag );
		Scene.Camera.FieldOfView = _fov;
	}

	ReplayGhost GhostOf( Track track )
	{
		if ( _ghosts.TryGetValue( track.Id, out var known ) && known.IsValid() ) return known;
		return _ghosts[track.Id] = ReplayGhost.Create( Scene, track.Look, track.Model );
	}

	/// <summary>How it was at some moment, between the two that are known.</summary>
	static bool Find( Track track, float time, out Sample sample )
	{
		sample = default;
		var all = track.Samples;
		if ( all.Count == 0 || time < all[0].Time ) return false;
		int low = 0, high = all.Count - 1;
		while ( low < high )
		{
			int middle = (low + high + 1) / 2;
			if ( all[middle].Time <= time ) low = middle;
			else high = middle - 1;
		}
		sample = all[low];
		if ( low == all.Count - 1 ) return true;
		var next = all[low + 1];
		float share = Math.Clamp( (time - sample.Time) / MathF.Max( 0.001f, next.Time - sample.Time ), 0, 1 );
		// Someone who was put somewhere else wasn't in between
		if ( sample.Place.Distance( next.Place ) > 150 ) return true;
		(sample.Place, sample.Eye) = (Vector3.Lerp( sample.Place, next.Place, share ), Vector3.Lerp( sample.Eye, next.Eye, share ));
		sample.Turn = Rotation.Slerp( sample.Turn, next.Turn, share );
		sample.State.Velocity = Vector3.Lerp( sample.State.Velocity, next.State.Velocity, share );
		sample.State.Yaw += MathX.DeltaDegrees( sample.State.Yaw, next.State.Yaw ) * share;
		var (from, to) = (sample.State.Eyes, next.State.Eyes);
		sample.State.Eyes = new( from.pitch + MathX.DeltaDegrees( from.pitch, to.pitch ) * share, from.yaw + MathX.DeltaDegrees( from.yaw, to.yaw ) * share, 0 );
		return true;
	}

	void Show()
	{
		var mount = Mount;
		foreach ( var track in _tracks.Values.ToArray() )
		{
			if ( track.Samples.Count == 0 ) continue;
			bool there = Find( track, _at, out var sample );
			// Things are gone once they stop, and so are those who left
			float last = track.Samples[^1].Time;
			bool dead = track.Died is { } died && _at >= MathF.Min( died, last + Pause );
			if ( !dead && _at > last + Pause * 3 ) there = false;
			if ( !there && !_ghosts.ContainsKey( track.Id ) ) continue;
			var ghost = GhostOf( track );
			if ( !there ) ghost.Hide();
			else if ( track.Look is null ) ghost.Place( sample.Place, sample.Turn );
			else if ( dead ) ghost.Fall( sample.Place, sample.State.Yaw, track.Clip );
			else ghost.Act( sample.Place, sample.State, mount.GetGun( sample.Gun ), track.Id == _killer );
		}
		ShowEyes( mount );
		for ( ; _next < _moments.Count && _moments[_next].Time <= _at; _next++ ) Repeat( mount, _moments[_next] );
		CoverLater();
	}

	/// <summary>Look through the eyes of the killer.</summary>
	void ShowEyes( GameMount mount )
	{
		if ( !_tracks.TryGetValue( _killer, out var track ) || !Find( track, _at, out var sample ) ) return;
		bool lives = _at <= track.Samples[^1].Time + Pause;
		// Those who fight by themselves get up and down in no time
		float height = sample.Eye.z - sample.Place.z;
		_height = _height < 0 ? height : MathX.Lerp( _height, height, MathF.Min( 1, Time.Delta * 10 ) );
		var camera = Scene.Camera;
		camera.WorldPosition = sample.Eye.WithZ( sample.Place.z + _height );
		camera.WorldRotation = sample.State.Eyes.ToRotation();
		var gun = lives ? mount.GetGun( sample.Gun ) : null;
		if ( _view is not null && _view.Gun != gun )
		{
			_view.Remove();
			_view = null;
		}
		if ( gun is null )
		{
			camera.FieldOfView = _fov;
			return;
		}
		_view ??= ReplayView.Create( Scene, gun, mount.Soldiers.FirstOrDefault( x => x.Id == track.Look ), Match.Current?.CamoOf( track.Id, gun.Id ) ?? 0 );
		_view.Update( sample.State );
		camera.FieldOfView = Gun.Zoom( _fov, gun, _view.Aim );
	}

	void PlaceView()
	{
		if ( !IsOn || _view is null || !Scene.Camera.IsValid() ) return;
		_view.Place( Scene.Camera );
	}

	void Repeat( GameMount mount, in Moment moment )
	{
		switch ( moment.What )
		{
			case Happening.Shot:
				if ( moment.Who == _killer ) _view?.Shoot();
				if ( _ghosts.TryGetValue( moment.Who, out var shooter ) && shooter.IsValid() ) shooter.Shoot( moment.Who != _killer );
				break;
			case Happening.Strike:
				if ( moment.Who == _killer ) _view?.Strike();
				if ( _ghosts.TryGetValue( moment.Who, out var striker ) && striker.IsValid() ) striker.Strike();
				break;
			// The gun in front of the eyes makes some of them by itself
			case Happening.Sound when _view?.MakesSound( moment.Name ) != true || moment.Place.Position.Distance( Scene.Camera.WorldPosition ) > 60:
				mount.Sounds?.PlayAt( moment.Name, moment.Place.Position );
				break;
			case Happening.Effect when _view?.Gun.Weapon.ViewBrass != moment.Name || moment.Place.Position.Distance( Scene.Camera.WorldPosition ) > 60:
				EffectSystem.Play( Scene, moment.Name, moment.Place );
				break;
			case Happening.Streak:
				if ( mount.Guns.FirstOrDefault( x => x.Tracer is not null )?.Tracer is { } look ) EffectSystem.Shoot( Scene, look, moment.Place.Position, moment.To );
				break;
		}
	}

	/// <summary>Leave out what wasn't there yet: bodies, and what they dropped.</summary>
	void CoverLater()
	{
		float first = _died - Before - Delay;
		// Whoever falls within the replay does that as a copy
		foreach ( var (body, since) in _bodies )
			if ( body.IsValid() && since > MathF.Max( first, _tracks.TryGetValue( _killer, out var track ) ? track.Samples[0].Time : first ) && !body.Tags.Has( LiveTag ) ) body.Tags.Add( LiveTag );
		foreach ( var loot in Scene.GetAllComponents<Loot>() )
		{
			if ( loot.GetComponent<ModelRenderer>( true ) is not { } renderer ) continue;
			bool later = Time.Now - loot.Age > _at;
			if ( renderer.Enabled != later ) continue;
			renderer.Enabled = !later;
			if ( later ) _covered.Add( renderer );
		}
	}

	public override void Dispose()
	{
		_part = Part.Off;
		Forget();
		base.Dispose();
	}
}
