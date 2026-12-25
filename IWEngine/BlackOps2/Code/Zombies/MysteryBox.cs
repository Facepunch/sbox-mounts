namespace BlackOps2;

/// <summary>What a mystery box is up to.</summary>
public enum BoxState { Closed, Rising, Offering, Closing, Bear, Leaving, Gone, Arriving }

/// <summary>
/// Opens up, goes through a lot of guns and offers one of them for a while. After enough guns there's a teddy bear in it
/// instead, and the box moves somewhere else.
/// </summary>
[Hide]
public sealed class MysteryBox : Component
{
	const float OfferTime = 12, BearTime = 2.5f, GoneTime = 5;
	/// <summary>Where the guns come from, and how far they rise.</summary>
	const float Lowest = 12, Rise = 38;
	/// <summary>It never moves before this many guns, and for the first time it always does after so many.</summary>
	const int FewestGuns = 4, MostGunsAtFirst = 8;
	const int Extras = 9;
	/// <summary>The light that shows where it is, the flash when it gets there and the shine of what's inside.</summary>
	const string Beam = "maps/zombie/fx_zmb_tranzit_marker", Flash = "maps/zombie/fx_zmb_tranzit_marker_fl", Shine = "maps/zombie/fx_zmb_tranzit_marker_glow";
	const float BeamPower = 2.3f;
	const float BearFlight = 600, BearPause = 1;

	public BoxState State { get => (BoxState)SentState; private set => SentState = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentState { get; set; }
	[Sync( SyncFlags.FromHost )] string Prize { get; set; }
	[Sync( SyncFlags.FromHost )] Guid Buyer { get; set; }

	Machine _machine;
	BoxState _shown;
	TimeSince _since = 100, _hostSince = 100;
	int _sold, _moved, _paid;
	bool _landed;
	ModelRenderer _prize;
	Model _prizeModel, _bear;
	readonly List<Model> _extras = [];
	LiveEffect _beam, _glow;
	string _loading;
	bool _hasGraph;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static SoundLibrary Sounds => Mount?.Sounds;

	protected override void OnStart()
	{
		_machine = GetComponent<Machine>();
		_prize = Child( "Prize" ).AddComponent<ModelRenderer>( false );
		_ = Load();
	}

	GameObject Child( string name )
	{
		var child = new GameObject( GameObject, true, name );
		child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		return child;
	}

	/// <summary>Get some guns to show, one after another, so that nobody notices.</summary>
	async Task Load()
	{
		await Sandbox.Mounting.Directory.Mount( GameMount.Id );
		if ( Mount is not { Box: { } rig } mount ) return;
		var graph = await ClipGraph.LoadPreparedAsync( rig.GraphPath );
		while ( this.IsValid() && _machine is { Renderer: not SkinnedModelRenderer { Enabled: true } } ) await Task.DelayRealtimeSeconds( 0.1f );
		if ( !this.IsValid() || _machine?.Renderer is not SkinnedModelRenderer renderer ) return;
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = graph;
		_hasGraph = true;
		if ( mount.FindModel( "zombie_teddybear" ) is { } bear ) _bear = await ModelLoader.LoadPreparedAsync( bear );
		foreach ( var gun in mount.Guns.Where( x => !x.Upgraded ).OrderBy( _ => Game.Random.Float() ).Take( Extras ).ToArray() )
		{
			if ( await gun.LoadWorldAsync() is { IsValid: true, IsError: false } model ) _extras.Add( model );
			if ( !this.IsValid() ) return;
		}
	}

	async Task LoadPrize( string gun )
	{
		_loading = gun;
		_prizeModel = null;
		var model = gun == ZombiesMode.MonkeyPrize ? await ModelLoader.LoadPreparedAsync( Mount?.FindModel( MonkeyRig.ModelName ) ) : Mount?.GetGun( gun ) is { } kind ? await kind.LoadWorldAsync() : null;
		if ( this.IsValid() && _loading == gun ) _prizeModel = model;
	}

	static ZombiesMode Mode => ZombiesMode.Current;

	/// <summary>Whether a player can do anything with it now.</summary>
	internal bool IsFor( PlayerController player ) => State == BoxState.Closed || State == BoxState.Offering && player.Network.OwnerId == Buyer;
	internal string Offered => State == BoxState.Offering ? Prize == ZombiesMode.MonkeyPrize ? "Monkey Bombs" : Mount?.GetGun( Prize )?.Title : null;

	/// <summary>Pay for a gun or take it, on the host.</summary>
	internal bool Use( PlayerController player )
	{
		if ( !IsFor( player ) || Mode is not { } mode ) return false;
		if ( State == BoxState.Offering )
		{
			if ( !mode.TakePrize( player, Prize ) ) return false;
			Go( BoxState.Closing );
			return true;
		}
		if ( _machine.Kind is not { } kind || mode.PickPrize( player ) is not { } prize ) return false;
		_paid = mode.CostFor( player, kind );
		if ( !mode.Buy( player, kind ) ) return false;
		_sold++;
		Prize = Moves() && mode.HasBoxPlace ? "" : prize;
		Buyer = player.Network.OwnerId;
		Go( BoxState.Rising );
		return true;
	}

	/// <summary>The game's own odds for a teddy bear.</summary>
	bool Moves()
	{
		if ( _sold <= FewestGuns ) return false;
		if ( _moved == 0 && _sold > MostGunsAtFirst ) return true;
		return Game.Random.Int( 1, 100 ) <= (_sold <= 8 ? 15 : _sold <= 12 ? 30 : 50);
	}

	void Go( BoxState state )
	{
		State = state;
		_hostSince = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy && !Networking.IsHost || !Networking.IsHost || Mount?.Box is not { } rig ) return;
		switch ( State )
		{
			case BoxState.Rising when _hostSince > rig.RiseTime:
				Go( Prize == "" ? BoxState.Bear : BoxState.Offering );
				break;
			case BoxState.Offering when _hostSince > OfferTime:
				Go( BoxState.Closing );
				break;
			case BoxState.Closing when _hostSince > rig.TimeOf( BoxMove.Close ):
			case BoxState.Arriving when _hostSince > rig.TimeOf( BoxMove.Arrive ):
				Go( BoxState.Closed );
				break;
			case BoxState.Bear when _hostSince > BearTime:
				Mode?.Refund( Buyer, _paid );
				Go( BoxState.Leaving );
				break;
			case BoxState.Leaving when _hostSince > rig.TimeOf( BoxMove.Leave ):
				Go( BoxState.Gone );
				break;
			case BoxState.Gone when _hostSince > GoneTime:
				_moved++;
				_sold = 0;
				if ( Mode?.NextBoxPlace( WorldTransform ) is { } place ) WorldTransform = place;
				Transform.ClearInterpolation();
				Go( BoxState.Arriving );
				break;
		}
	}

	protected override void OnUpdate()
	{
		if ( !_prize.IsValid() || Mount?.Box is not { } rig ) return;
		if ( _shown != State )
		{
			_shown = State;
			_since = 0;
			_landed = false;
			Hear( State );
			if ( State == BoxState.Rising ) _ = LoadPrize( Prize );
		}
		// It hits the ground a moment before it lies still
		if ( _shown == BoxState.Arriving && !_landed && _since > rig.TimeOf( BoxMove.Arrive ) - 0.26f )
		{
			_landed = true;
			Sounds?.Play( "zmb_box_poof_land", GameObject, Vector3.Zero );
		}
		Move( rig );
		ShowPrize( rig );
		Light();
	}

	bool IsMarked => this.IsValid() && Active && _shown is not (BoxState.Leaving or BoxState.Gone);
	bool IsShining => this.IsValid() && Active && _shown is BoxState.Rising or BoxState.Offering or BoxState.Bear;

	void Light()
	{
		if ( IsMarked && _beam is null or { Done: true } )
		{
			_beam = EffectSystem.PlayOn( Scene, Beam, () => IsMarked ? new Transform( WorldPosition, Rotation.LookAt( Vector3.Up, WorldRotation.Forward ) ) : null );
			if ( _beam is not null )
			{
				_beam.Power = BeamPower;
				EffectSystem.Play( Scene, Flash, WorldPosition );
			}
		}
		// This one looks down
		if ( IsShining && _glow is null or { Done: true } )
			_glow = EffectSystem.PlayOn( Scene, Shine, () => IsShining ? new Transform( WorldPosition, Rotation.LookAt( Vector3.Down, WorldRotation.Forward ) ) : null );
	}

	void Hear( BoxState state )
	{
		if ( Sounds is not { } sounds ) return;
		void Play( params string[] names )
		{
			if ( sounds.FirstOf( names ) is { } sound ) sounds.Play( sound, GameObject, Vector3.Up * 20 );
		}
		switch ( state )
		{
			case BoxState.Rising:
				Play( "zmb_lid_open" );
				Play( "zmb_music_box", "mus_mystery_box" );
				break;
			case BoxState.Closing:
				Play( "zmb_lid_close" );
				break;
			case BoxState.Bear:
				Play( "zmb_laugh_child", "zmb_hellbox_bear" );
				break;
			case BoxState.Leaving:
				Play( "zmb_box_move" );
				break;
			case BoxState.Gone or BoxState.Arriving:
				Play( "zmb_box_poof" );
				break;
		}
	}

	void Move( BoxRig rig )
	{
		if ( _machine is not { Renderer: SkinnedModelRenderer { IsValid: true } renderer } || !_hasGraph ) return;
		bool there = _shown != BoxState.Gone;
		if ( renderer.Enabled != there ) renderer.Enabled = there;
		if ( _machine.Collider.IsValid() ) _machine.Collider.Enabled = there && _shown != BoxState.Arriving;
		if ( !there || !renderer.Animation.IsValid ) return;
		var move = _shown switch { BoxState.Leaving => BoxMove.Leave, BoxState.Arriving => BoxMove.Arrive, BoxState.Closing => BoxMove.Close, _ => BoxMove.Open };
		float time = _shown == BoxState.Closed ? 0 : _since;
		renderer.Animation.Parameters.Set( ClipGraph.State, rig[move] );
		renderer.Animation.Parameters.Set( ClipGraph.TimeOf( rig[move] ), Math.Clamp( time / rig.TimeOf( move ), 0, 1 ) );
	}

	void ShowPrize( BoxRig rig )
	{
		Model model = null;
		float height = Lowest + Rise;
		switch ( _shown )
		{
			case BoxState.Rising:
				float done = Math.Clamp( _since / rig.RiseTime, 0, 1 );
				height = Lowest + Rise * MathF.Sin( done * MathF.PI / 2 );
				int turn = rig.Switches.Count( x => x <= _since );
				model = turn >= rig.Switches.Length ? _loading == "" ? _bear : _prizeModel : _extras.Count > 0 ? _extras[turn % _extras.Count] : null;
				break;
			case BoxState.Offering:
				// Those who wait too long see it sink back
				height = Lowest + Rise * (1 - MathF.Pow( Math.Clamp( _since / OfferTime, 0, 1 ), 2 ));
				model = _prizeModel;
				break;
			case BoxState.Bear:
				height += BearFlight * MathF.Pow( MathF.Max( 0, _since - BearPause ), 2 );
				model = _bear;
				break;
		}
		if ( model is null || !model.IsValid() )
		{
			_prize.Enabled = false;
			return;
		}
		if ( _prize.Model != model ) _prize.Model = model;
		_prize.Enabled = true;
		// Guns lie along the box, and the bear looks at whoever opened it
		_prize.LocalTransform = new Transform( new Vector3( -model.Bounds.Center.x, 0, height ), model == _bear || Prize == ZombiesMode.MonkeyPrize && model == _prizeModel ? Rotation.FromYaw( 90 ) : Rotation.Identity );
	}
}
