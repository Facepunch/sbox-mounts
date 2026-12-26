namespace BlackOps2;

/// <summary>
/// A door or a pile of things in the way, until someone pays to get rid of it. Everyone has their own, and the host says
/// which ones are open.
/// </summary>
[Hide]
public sealed class Barrier : Component, Component.IPressable, IShop
{
	/// <summary>How long doors take to turn, and things to shake, rise and vanish.</summary>
	const float TurnTime = 1, ShakeTime = 0.6f, RiseTime = 0.75f;
	const float ShakeStep = 0.1f, ShakeAngle = 10;
	/// <summary>Doors wait for people this close before they're solid again.</summary>
	const float Leaf = 60;
	/// <summary>The physics need a moment before zombies can find the new way.</summary>
	const float PathDelay = 0.15f;
	const string Poof = "misc/fx_zombie_couch_effect", Dust = "maps/zombie/fx_dust_ceiling_impact_lg_mdbrown";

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
	Vector3 Middle => Plan.Counters.Aggregate( ( a, b ) => a + b ) / Plan.Counters.Length;

	IEnumerable<Vector3> IShop.Counters => _open || Plan is null ? [] : Plan.Counters;
	string IShop.Verb => "to";
	(string, int, string)? IShop.Offer( PlayerController player ) => Offer( player );
	void IShop.Buy( PlayerController player ) => Press( player );

	(string Title, int Cost, string Problem)? Offer( PlayerController player )
	{
		if ( _open || Plan is null || Mode is not { } mode || ZombiesMode.IsDown( player ) || ZombiesMode.IsDrinking( player ) ) return null;
		return (Plan.IsDebris ? "clear the way" : "open the door", mode.CostOf( Plan ), mode.WhyNot( player, Plan ));
	}

	void Press( PlayerController player )
	{
		if ( Offer( player ) is not { } offer ) return;
		if ( offer.Problem is null ) ZombiesMode.Open( player, Plan.Id );
		else if ( Sounds is { } sounds ) sounds.PlayAt( sounds.FirstOf( "zmb_no_cha_ching", "evt_perk_deny" ), Middle );
	}

	static PlayerController Who( IPressable.Event e ) => e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>() : null;
	bool IPressable.CanPress( IPressable.Event e ) => Who( e ) is { } player && Offer( player ) is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Who( e ) is not { } player ) return false;
		Press( player );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( Who( e ) is not { } player || Offer( player ) is not { } offer ) return null;
		var title = Plan.IsDebris ? "Clear the way" : "Open the door";
		return new IPressable.Tooltip( offer.Cost > 0 ? $"{title} [{offer.Cost}]" : title, "door_open", offer.Problem ?? "", offer.Problem is null, this );
	}

	// Maps are built while another clock runs
	protected override void OnStart() => _since = 100;

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		bool open = Plan.StartsOpen || mode.IsOpen( Plan.Id );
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
		if ( _wantsPaths && _paths )
		{
			_wantsPaths = false;
			Scene.NavMesh.RequestTilesGeneration( BBox.FromPoints( Plan.Counters.Concat( Plan.Parts.Select( x => x.At.Position ) ) ).Grow( Leaf * 2 ) );
		}
	}

	void Begin( bool heard )
	{
		SetSolid( false );
		if ( !heard || Sounds is not { } sounds ) return;
		sounds.PlayAt( "zmb_cha_ching", Middle );
		sounds.PlayAt( Plan.IsDebris ? sounds.FirstOf( "zmb_weap_wall" ) : sounds.FirstOf( "zmb_door_slide_open", "zmb_small_wood_door" ), Middle );
		if ( !Plan.IsDebris ) return;
		sounds.PlayAt( "zmb_lightning_l", Middle );
		foreach ( var part in Plan.Parts.Where( x => x.Lift is not null ) ) EffectSystem.Play( Scene, Poof, part.At.Position );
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
		float done = MathX.Clamp( _since / TurnTime, 0, 1 );
		for ( int i = 0; i < Parts.Length; i++ )
			if ( Parts[i].IsValid() && Plan.Parts[i] is { Open: { } open } part ) (Parts[i].WorldPosition, Parts[i].WorldRotation) = (Vector3.Lerp( part.At.Position, open.Position, done ), Rotation.Slerp( part.At.Rotation, open.Rotation, done ));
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
			if ( part.Lift is { } end && _since < 10 )
			{
				EffectSystem.Play( Scene, Dust, end );
				Sounds?.PlayAt( "zmb_zombie_spawn", end );
			}
			Parts[i].Enabled = false;
		}
	}
}
