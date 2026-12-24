namespace WorldAtWar;

/// <summary>What the mystery box is up to.</summary>
public enum BoxState { Closed, Rising, Offering, Closing, Bear, Leaving, Gone, Arriving }

/// <summary>
/// Shows the mystery box: it opens up, goes through a lot of guns and offers one of them for a while. The host says what it
/// does and where it is. Where it isn't lies something else.
/// </summary>
[Hide]
public sealed class MysteryBox : Component, IShop
{
	/// <summary>Where the guns come from, and how far they rise.</summary>
	const float Lowest = 8, Rise = 40;
	const float LidAngle = 105, LidTime = 0.5f, FlyHeight = 50;
	const float BearFlight = 600, BearPause = 1;
	const int Extras = 9;
	const string Shine = "env/light/fx_ray_sun_sm_short", Poof = "misc/fx_zombie_couch_effect";
	/// <summary>The light that shows from afar where it is.</summary>
	static string[] Beams => ["maps/zombie/fx_zombie_factory_marker", "maps/zombie/fx_zombie_lght_marker"];

	internal BoxPlan[] Plans { get; set; }
	internal (GameObject Base, GameObject Lid, GameObject Rubble)[] Parts { get; set; }

	BoxState _shown;
	int _place = -1;
	TimeSince _since = 100;
	ModelRenderer _prize;
	Model _prizeModel, _bear;
	readonly List<Model> _extras = [];
	LiveEffect _glow, _beam;
	SoundHandle _tune;
	string _loading;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static SoundLibrary Sounds => Mount?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;

	string IShop.Id => "box";
	IEnumerable<Vector3> IShop.Counters => Plans is null || Mode is not { } mode || mode.BoxPlace >= Plans.Length ? [] : [Plans[mode.BoxPlace].Counter];
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode?.OfferBox( player );
	bool IShop.Sell( PlayerController player ) => Mode?.UseBox( player ) == true;

	protected override void OnStart()
	{
		var shape = new GameObject( GameObject, true, "Prize" );
		shape.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_prize = shape.AddComponent<ModelRenderer>( false );
		_ = Load();
	}

	/// <summary>Get some guns to show, one after another, so that nobody notices.</summary>
	async Task Load()
	{
		await Sandbox.Mounting.Directory.Mount( GameMount.Id );
		if ( Mount is not { } mount ) return;
		if ( mount.FindModel( "zombie_teddybear" ) is { } bear ) _bear = await ModelLoader.LoadPreparedAsync( bear );
		foreach ( var gun in mount.Guns.Where( x => !x.Upgraded ).OrderBy( _ => Game.Random.Float() ).Take( Extras ).ToArray() )
		{
			if ( !this.IsValid() ) return;
			if ( await gun.LoadWorldAsync() is { IsValid: true, IsError: false } model ) _extras.Add( model );
		}
	}

	async Task LoadPrize( string gun )
	{
		_loading = gun;
		_prizeModel = null;
		var model = Mount?.GetGun( gun ) is { } kind ? await kind.LoadWorldAsync() : null;
		if ( this.IsValid() && _loading == gun ) _prizeModel = model;
	}

	protected override void OnUpdate()
	{
		if ( Plans is null || !_prize.IsValid() || Mode is not { } mode ) return;
		if ( _place != mode.BoxPlace )
		{
			_place = Math.Clamp( mode.BoxPlace, 0, Plans.Length - 1 );
			for ( int i = 0; i < Parts.Length; i++ )
			{
				bool here = i == _place;
				foreach ( var part in new[] { Parts[i].Base, Parts[i].Lid } ) if ( part.IsValid() ) part.Enabled = here;
				if ( Parts[i].Rubble.IsValid() ) Parts[i].Rubble.Enabled = !here;
			}
		}
		if ( _shown != mode.Box )
		{
			_shown = mode.Box;
			_since = 0;
			Hear();
			if ( _shown == BoxState.Rising ) _ = LoadPrize( mode.Prize );
		}
		var plan = Plans[_place];
		Move( plan, Parts[_place] );
		ShowPrize( plan );
		if ( Plans.Length > 1 && IsMarked && _beam is null or { Done: true } )
			_beam = Beams.Select( x => EffectSystem.PlayOn( Scene, x, () => IsMarked ? new Transform( Plans[_place].Base.At.Position, Rotation.LookAt( Vector3.Up ) ) : null ) ).FirstOrDefault( x => x is not null );
		if ( IsShining && _glow is null or { Done: true } ) _glow = EffectSystem.PlayOn( Scene, Shine, () => IsShining ? new Transform( Plans[_place].Base.At.Position, Rotation.LookAt( Vector3.Up ) ) : null );
	}

	bool IsMarked => this.IsValid() && Active && _place >= 0 && _shown is not (BoxState.Leaving or BoxState.Gone or BoxState.Arriving);
	bool IsShining => this.IsValid() && Active && _shown is BoxState.Rising or BoxState.Offering or BoxState.Bear;

	void Hear()
	{
		if ( Sounds is not { } sounds ) return;
		var at = Plans[_place].Base.At.Position + Vector3.Up * 20;
		_tune?.Stop( 0.2f );
		switch ( _shown )
		{
			case BoxState.Rising:
				sounds.PlayAt( "lid_open", at );
				_tune = sounds.Play( "music_box", Parts[_place].Base, Vector3.Up * 20 );
				break;
			case BoxState.Closing:
				sounds.PlayAt( "lid_close", at );
				break;
			case BoxState.Bear:
				if ( sounds.FirstOf( "sam_fly_laugh", "laugh_child" ) is { } laugh ) sounds.PlayAt( laugh, at );
				break;
			case BoxState.Leaving:
				sounds.PlayAt( "whoosh", at );
				sounds.PlayAt( "box_move", at );
				break;
			case BoxState.Gone or BoxState.Arriving:
				sounds.PlayAt( "box_poof", at );
				EffectSystem.Play( Scene, Poof, at );
				break;
		}
	}

	void Move( BoxPlan plan, (GameObject Base, GameObject Lid, GameObject Rubble) parts )
	{
		if ( !parts.Base.IsValid() || !parts.Lid.IsValid() ) return;
		bool there = _shown != BoxState.Gone;
		if ( parts.Base.Enabled != there ) parts.Base.Enabled = parts.Lid.Enabled = there;
		float turned = Math.Clamp( _since / LidTime, 0, 1 );
		float open = _shown switch { BoxState.Rising => turned, BoxState.Offering or BoxState.Bear => 1, BoxState.Closing or BoxState.Leaving => 1 - turned, _ => 0 };
		var lift = Vector3.Zero;
		var shake = Rotation.Identity;
		if ( _shown is BoxState.Leaving or BoxState.Arriving )
		{
			float done = Math.Clamp( _since / (_shown == BoxState.Leaving ? ZombiesMode.BoxLeaveTime : ZombiesMode.BoxArriveTime), 0, 1 );
			lift = Vector3.Up * FlyHeight * (_shown == BoxState.Leaving ? done : 1 - done);
			shake = Rotation.FromRoll( MathF.Sin( _since * 40 ) * 5 * (_shown == BoxState.Leaving ? done : 1 - done) );
		}
		var from = plan.Base.At;
		var to = new Transform( from.Position + lift, from.Rotation * shake );
		parts.Base.WorldTransform = to;
		parts.Lid.WorldTransform = to.ToWorld( from.ToLocal( plan.Lid.At.WithRotation( plan.Lid.At.Rotation * Rotation.FromRoll( LidAngle * open ) ) ) );
	}

	void ShowPrize( BoxPlan plan )
	{
		Model model = null;
		float height = Lowest + Rise;
		switch ( _shown )
		{
			case BoxState.Rising:
				height = Lowest + Rise * MathF.Sin( Math.Clamp( _since / ZombiesMode.BoxRiseTime, 0, 1 ) * MathF.PI / 2 );
				int turn = TurnAt( _since );
				model = turn < 0 ? Mode.Prize == "" ? _bear : _prizeModel : _extras.Count > 0 ? _extras[turn % _extras.Count] : null;
				break;
			case BoxState.Offering:
				// Those who wait too long see it sink back
				height = Lowest + Rise * (1 - Math.Clamp( _since / ZombiesMode.BoxOfferTime, 0, 1 ));
				model = _prizeModel;
				break;
			case BoxState.Bear:
				height += BearFlight * MathF.Pow( MathF.Max( 0, _since - BearPause ), 2 );
				model = _bear;
				break;
		}
		_prize.Enabled = model.IsValid();
		if ( !_prize.Enabled ) return;
		if ( _prize.Model != model ) _prize.Model = model;
		// Guns lie along the box, and the bear looks at whoever opened it
		var turned = plan.Lid.At.Rotation.Angles().WithPitch( 0 ).WithRoll( 0 ).ToRotation() * Rotation.FromYaw( model == _bear ? 90 : 0 );
		var middle = plan.Base.At.Position + Vector3.Up * height;
		_prize.WorldRotation = turned;
		_prize.WorldPosition = middle - turned * model.Bounds.Center.WithZ( 0 );
	}

	/// <summary>Which of the guns it shows now, or -1 for the last one. They change more and more slowly, like in the game's script.</summary>
	static int TurnAt( float time )
	{
		for ( int i = 0; i < 40; i++ )
		{
			time -= i switch { < 20 => 0.05f, < 30 => 0.1f, < 35 => 0.2f, < 38 => 0.3f, _ => 0 };
			if ( time < 0 ) return i;
		}
		return -1;
	}
}
