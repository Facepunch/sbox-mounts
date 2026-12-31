namespace IWEngine.WorldAtWar;

/// <summary>
/// A door or a pile of things in the way, until someone pays to get rid of it. Everyone has their own, and the host says
/// which ones are open.
/// </summary>
[Hide]
public sealed class Barrier : Component, IShop
{
	/// <summary>How long things shake, rise and vanish.</summary>
	const float ShakeTime = 0.6f, RiseTime = 0.75f;
	const float ShakeStep = 0.1f, ShakeAngle = 10;
	/// <summary>Doors wait for people this close before they're solid again.</summary>
	const float Leaf = 60;
	/// <summary>The physics need a moment before zombies can find the new way.</summary>
	const float PathDelay = 0.15f;
	const string Poof = "misc/fx_zombie_couch_effect";

	internal BarrierPlan Plan { get; set; }
	/// <summary>One for each part of the plan.</summary>
	internal GameObject[] Parts { get; set; } = [];

	bool _open, _solid = true, _checked;
	TimeSince _since;
	TimeUntil _shake, _paths;
	bool _wantsPaths;
	Rotation _tilt = Rotation.Identity;

	internal bool IsOpen => _open;
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;
	Vector3 Middle => Plan.Parts.Aggregate( Vector3.Zero, ( a, b ) => a + b.At.Position ) / Math.Max( 1, Plan.Parts.Length );

	string IShop.Id => Plan?.Id;
	IEnumerable<Vector3> IShop.Counters => _open || Plan is null ? [] : Plan.Counters;
	string IShop.Verb => "to";
	(string, int, string)? IShop.Offer( PlayerController player ) => _open || Plan is null || Mode is not { } mode ? null
		: (Plan.IsDebris ? "clear debris" : "open door", Plan.Cost, Plan.OpensWithPower && mode.Phase != RoundPhase.Off ? "The door needs electricity" : null);

	bool IShop.Sell( PlayerController player ) => Mode?.Open( Plan.Id ) == true;

	// Maps are built while another clock runs
	protected override void OnStart() => _since = 100;

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		bool open = mode.IsOpen( Plan.Id ) || Plan.OpensWithPower && mode.HasPower;
		if ( open != _open )
		{
			_open = open;
			// It was open before we got here
			_since = open && !_checked ? 100 : 0;
			if ( open ) Begin( _checked );
			else Close();
		}
		_checked = true;
		if ( _open && !_solid ) Move();
		if ( !_wantsPaths || !_paths ) return;
		_wantsPaths = false;
		Scene.NavMesh.RequestTilesGeneration( BBox.FromPoints( Plan.Counters.Concat( Plan.Parts.Select( x => x.At.Position ) ) ).Grow( Leaf * 2 ) );
	}

	void Begin( bool heard )
	{
		SetSolid( false );
		if ( !heard || Sounds is not { } sounds ) return;
		if ( !Plan.IsDebris )
		{
			sounds.PlayAt( Plan.Counters.Length == 0 ? sounds.FirstOf( "bridge_lower", "door_slide_open" ) : sounds.FirstOf( Plan.Parts.Any( x => x.Open is { } to && to.Rotation.Distance( x.At.Rotation ) > 5 ) ? "door_rotate_open" : "door_slide_open", "door_slide_open" ), Middle );
			return;
		}
		sounds.PlayAt( "weap_wall", Middle );
		sounds.PlayAt( "lightning_l", Middle );
		foreach ( var part in Plan.Parts.Where( x => x.Lift is not null ) ) Effects.Play( Scene, Poof, part.At.Position );
	}

	void Close()
	{
		for ( int i = 0; i < Parts.Length; i++ )
		{
			if ( !Parts[i].IsValid() ) continue;
			Parts[i].Enabled = true;
			Parts[i].WorldTransform = Plan.Parts[i].At;
		}
		SetSolid( true );
	}

	/// <param name="moved">Only what has moved out of the way.</param>
	void SetSolid( bool solid, bool moved = false )
	{
		_solid = solid;
		foreach ( var part in Parts.Where( ( x, i ) => x.IsValid() && (!moved || Plan.Parts[i].Open is not null) ) )
			foreach ( var collider in part.GetComponentsInChildren<Collider>( true ) ) collider.Enabled = solid;
		_paths = PathDelay;
		_wantsPaths = true;
	}

	void Move()
	{
		if ( Plan.IsDebris )
		{
			Lift();
			return;
		}
		float done = MathX.Clamp( _since / Plan.Time, 0, 1 ), eased = done * done * (3 - 2 * done);
		for ( int i = 0; i < Parts.Length; i++ )
			if ( Parts[i].IsValid() && Plan.Parts[i] is { Open: { } open } part ) (Parts[i].WorldPosition, Parts[i].WorldRotation) = (Vector3.Lerp( part.At.Position, open.Position, eased ), Rotation.Slerp( part.At.Rotation, open.Rotation, eased ));
		if ( done < 1 || Plan.Parts.Any( x => Scene.GetAllComponents<PlayerController>().Any( y => y.WorldPosition.WithZ( 0 ).Distance( x.At.Position.WithZ( 0 ) ) < Leaf && MathF.Abs( y.WorldPosition.z - x.At.Position.z ) < 90 ) ) ) return;
		SetSolid( true, true );
	}

	/// <summary>Shake, and get thrown up into the air by whatever is out there.</summary>
	void Lift()
	{
		if ( _shake )
		{
			_shake = ShakeStep;
			_tilt = new Angles( Game.Random.Float( -ShakeAngle, ShakeAngle ), Game.Random.Float( -ShakeAngle, ShakeAngle ), Game.Random.Float( -ShakeAngle, ShakeAngle ) ).ToRotation();
		}
		float rise = MathX.Clamp( (_since - ShakeTime) / RiseTime, 0, 1 );
		for ( int i = 0; i < Parts.Length; i++ )
		{
			if ( !Parts[i].IsValid() || !Parts[i].Enabled ) continue;
			var part = Plan.Parts[i];
			if ( part.Lift is { } goal )
			{
				Parts[i].WorldPosition = Vector3.Lerp( part.At.Position, goal, rise * rise );
				Parts[i].WorldRotation = Rotation.Slerp( Parts[i].WorldRotation, part.At.Rotation * _tilt * Rotation.FromYaw( rise * 180 ), MathF.Min( 1, Time.Delta * 12 ) );
			}
			if ( rise < 1 && part.Lift is not null ) continue;
			if ( part.Lift is { } end && _since < 10 ) Sounds?.PlayAt( "zombie_spawn", end );
			Parts[i].Enabled = false;
		}
	}
}
