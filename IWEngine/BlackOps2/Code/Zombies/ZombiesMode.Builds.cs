namespace BlackOps2;

enum PartPhase { Lies, Carried, Built }

/// <summary>Where a part is.</summary>
/// <param name="Spot">One of its own places, or -1 if someone left it somewhere else.</param>
struct PartState
{
	internal PartPhase Phase { get; init; }
	internal int Spot { get; init; }
	internal Guid Holder { get; init; }
	internal Vector3 At { get; init; }
}

// Finding parts and putting them together
public sealed partial class ZombiesMode
{
	const float WorkTime = 3, WorkReach = 130;
	const int PartPhases = 3;

	[Sync( SyncFlags.FromHost )] NetDictionary<string, Vector4> Pieces { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<string, Guid> Holders { get; set; } = new();
	/// <summary>Where each thing is built, once someone has begun.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, string> Works { get; set; } = new();

	BuildPlan[] Builds => Map?.Layout.Builds ?? [];
	internal string BenchOf( BuildPlan plan ) => Works.GetValueOrDefault( plan.Id );
	internal PartState StateOf( BuildPlan plan, BuildPart part ) => StateOf( plan.KeyOf( part ) );
	PartState StateOf( string key ) => !Pieces.TryGetValue( key, out var packed ) ? default : new()
	{
		At = new( packed.x, packed.y, packed.z ),
		Phase = (PartPhase)((int)packed.w % PartPhases),
		Spot = (int)packed.w / PartPhases - 1,
		Holder = Holders.GetValueOrDefault( key )
	};

	/// <summary>Only the engine's own types can be sent to other players, so the phase and the spot share a number.</summary>
	void Lay( string key, PartState state )
	{
		if ( state.Holder == default ) Holders.Remove( key );
		else Holders[key] = state.Holder;
		Pieces[key] = new( state.At.x, state.At.y, state.At.z, (state.Spot + 1) * PartPhases + (int)state.Phase );
	}
	internal Transform PlaceOf( BuildPart part, PartState state ) => state.Spot >= 0 && state.Spot < part.Spots.Length ? part.Spots[state.Spot] : new Transform( state.At );
	internal bool IsBuilt( BuildPlan plan ) => Phase != RoundPhase.Off && plan.Parts.All( x => StateOf( plan, x ).Phase == PartPhase.Built );

	/// <summary>Whether something that has to be built first is there. Without rounds, everything is.</summary>
	internal bool IsThere( string id ) => Phase == RoundPhase.Off || Builds.FirstOrDefault( x => x.Id == id ) is not { } plan || IsBuilt( plan );

	/// <summary>The parts that someone has with them.</summary>
	IEnumerable<(BuildPlan Plan, BuildPart Part)> CarriedBy( PlayerController player ) =>
		Builds.SelectMany( x => x.Parts.Select( y => (Plan: x, Part: y) ) ).Where( x => StateOf( x.Plan, x.Part ) is { Phase: PartPhase.Carried } state && (x.Plan.IsShared || state.Holder == IdOf( player )) );

	/// <summary>The part of something that someone could add, by the part they carry. Batteries fit more than one thing.</summary>
	(string Carried, string Missing)[] FittingParts( PlayerController player, BuildPlan plan ) => CarriedBy( player ).Select( x =>
		(plan.KeyOf( x.Part ) is var own && x.Plan == plan ? own : x.Plan.KeyOf( x.Part ), plan.Parts.Where( y => y.Model == x.Part.Model && StateOf( plan, y ).Phase != PartPhase.Built ).Select( plan.KeyOf ).FirstOrDefault()) ).Where( x => x.Item2 is not null ).ToArray();

	internal bool CanBuild( PlayerController player, BuildPlan plan ) => !IsDown( player ) && !IsBuilt( plan ) && FittingParts( player, plan ).Length > 0;
	internal bool HasThe( PlayerController player, BuildPlan plan ) => plan.Gun is { } gun ? FindGun( player, gun ) is not null : GearOf( player ) == plan.Device;

	const string KitGun = "blundergat_zm", KitResult = "blundersplat_zm";
	internal string WhyNoKit( PlayerController player ) => BagOf( player )?.ActiveItem is Gun gun && PlainName( gun ) == KitGun ? null : "Hold the Blundergat";

	void ForgetBuilds()
	{
		Pieces.Clear();
		Holders.Clear();
		Works.Clear();
		ForgetGear();
	}

	/// <summary>Put every part at one of its places.</summary>
	void ResetBuilds()
	{
		ForgetBuilds();
		var taken = new HashSet<Vector3>();
		foreach ( var plan in Builds )
			foreach ( var part in plan.Parts )
			{
				// There's enough for the first time
				if ( plan.Id == BuildKind.Fuel )
				{
					Lay( plan.KeyOf( part ), new PartState { Phase = PartPhase.Built, Spot = 0 } );
					continue;
				}
				var free = Enumerable.Range( 0, part.Spots.Length ).Where( x => !taken.Contains( part.Spots[x].Position ) ).ToArray();
				int spot = free.Length > 0 ? Game.Random.FromArray( free ) : 0;
				taken.Add( part.Spots[spot].Position );
				Lay( plan.KeyOf( part ), new PartState { Spot = spot } );
			}
	}

	static bool IsFrom( PlayerController player ) => player.IsValid() && !(Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller);

	(BuildPlan Plan, BuildPart Part)? PartOf( string key ) => Builds.SelectMany( x => x.Parts.Select( y => ((BuildPlan, BuildPart)?)(x, y) ) ).FirstOrDefault( x => x.Value.Item1.KeyOf( x.Value.Item2 ) == key );

	[Rpc.Host]
	internal static void PickUp( PlayerController player, string key )
	{
		if ( Current is not { } mode || !IsFrom( player ) || IsDown( player ) || mode.PartOf( key ) is not var (plan, part) ) return;
		var state = mode.StateOf( plan, part );
		var at = mode.PlaceOf( part, state ).Position;
		if ( state.Phase != PartPhase.Lies || at.Distance( player.WorldPosition ) > WorkReach ) return;
		// Nobody can carry two of them
		if ( !plan.IsShared )
			foreach ( var (other, old) in mode.CarriedBy( player ).Where( x => !x.Plan.IsShared ).ToArray() ) mode.Leave( other.KeyOf( old ), at );
		mode.Lay( key, new PartState { Phase = PartPhase.Carried, Spot = state.Spot, Holder = IdOf( player ) } );
		HearAt( plan.IsShared ? "zmb_craftable_pickup" : "zmb_buildable_pickup", at );
	}

	void Leave( string key, Vector3 at ) => Lay( key, new PartState { Phase = PartPhase.Lies, Spot = -1, At = at } );

	[Rpc.Host]
	static void Build( PlayerController player, string id, string bench )
	{
		if ( Current is not { } mode || !IsFrom( player ) || mode.Builds.FirstOrDefault( x => x.Id == id ) is not { } plan || !mode.CanBuild( player, plan ) ) return;
		if ( plan.Benches.FirstOrDefault( x => x.Id == bench ) is not { } table || mode.BenchOf( plan ) is { } begun && begun != bench || table.Counter.Distance( player.WorldPosition ) > WorkReach ) return;
		mode.Works[id] = bench;
		foreach ( var (carried, missing) in mode.FittingParts( player, plan ) )
		{
			// It was meant for something else, so that one gets what is left
			if ( carried != missing ) mode.Lay( carried, mode.StateOf( missing ) );
			mode.Lay( missing, new PartState { Phase = PartPhase.Built, Spot = -1 } );
		}
		if ( mode.IsBuilt( plan ) ) mode.FinishBuild( plan, player );
		else HearAt( "zmb_buildable_piece_add", table.Counter );
	}

	void FinishBuild( BuildPlan plan, PlayerController builder )
	{
		HearAt( "zmb_buildable_complete", plan.Benches.First( x => x.Id == BenchOf( plan ) ).Counter );
		if ( plan.Machine is var (machine, at) && MachineKind.Find( machine ) is { } kind ) Put( kind, at );
		// Whoever puts in the last part gets it right away
		if ( builder.IsValid() && (plan.Gun is not null || plan.Device != Device.None) && !HasThe( builder, plan ) ) Hand( builder, plan );
	}

	/// <summary>Build everything now, for testing.</summary>
	internal void BuildAll()
	{
		foreach ( var plan in Builds.Where( x => !IsBuilt( x ) ) )
		{
			Works[plan.Id] = BenchOf( plan ) ?? plan.Benches[Array.IndexOf( Builds, plan ) % plan.Benches.Length].Id;
			foreach ( var part in plan.Parts ) Lay( plan.KeyOf( part ), new PartState { Phase = PartPhase.Built, Spot = -1 } );
			FinishBuild( plan, null );
		}
	}

	[Rpc.Host]
	internal static void TakeBuilt( PlayerController player, string id )
	{
		if ( Current is not { } mode || !IsFrom( player ) || IsDown( player ) || mode.Builds.FirstOrDefault( x => x.Id == id ) is not { } plan || !mode.IsBuilt( plan ) ) return;
		if ( plan.Benches.First( x => x.Id == mode.BenchOf( plan ) ).Counter.Distance( player.WorldPosition ) > WorkReach ) return;
		if ( plan.Id == BuildKind.Kit )
		{
			if ( mode.WhyNoKit( player ) is not null || BagOf( player ) is not { ActiveItem: Gun gun } bag ) return;
			var result = gun.GunName.Replace( KitGun[..^3], KitResult[..^3] );
			if ( Mount?.GetGun( result ) is null ) return;
			bag.Remove( gun );
			Give( player, result );
		}
		else if ( !mode.HasThe( player, plan ) ) mode.Hand( player, plan );
		else return;
		HearAt( "zmb_buildable_pickup_complete", player.WorldPosition );
	}

	void Hand( PlayerController player, BuildPlan plan )
	{
		if ( plan.Gun is { } gun ) Give( player, gun );
		else GiveGear( player, plan.Device );
	}

	/// <summary>Parts stay where their carriers fall or leave.</summary>
	void TendBuilds( PlayerController[] players )
	{
		foreach ( var player in players ) _lastPlaces[IdOf( player )] = player.WorldPosition;
		foreach ( var (key, state) in Pieces.Keys.Select( x => (x, StateOf( x )) ).Where( x => x.Item2.Phase == PartPhase.Carried ).ToArray() )
		{
			if ( PartOf( key ) is not var (plan, _) || plan.IsShared ) continue;
			if ( players.FirstOrDefault( x => IdOf( x ) == state.Holder ) is { } holder && !IsDown( holder ) ) continue;
			Leave( key, _lastPlaces.GetValueOrDefault( state.Holder ) );
		}
	}

	readonly Dictionary<Guid, Vector3> _lastPlaces = [];

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void HearAt( string sound, Vector3 at ) => Mount?.Sounds?.PlayAt( sound, at );

	// Working on something takes a while, and the button has to be held

	WorkBench _bench;
	BuildPlan _work;
	RealTimeSince _sinceWork;
	SoundHandle _workSound;
	float _speedBefore;

	internal void StartWork( WorkBench bench, BuildPlan plan )
	{
		(_bench, _work, _sinceWork) = (bench, plan, 0);
		_workSound?.Stop();
		_workSound = Mount?.Sounds is { } sounds ? sounds.Start( sounds.FirstOf( "zmb_buildable_loop", "zmb_craftable_loop" ), bench.Plan.Counter ) : null;
	}

	/// <summary>Go on with it for as long as they hold the button.</summary>
	void ReadWork( PlayerController me )
	{
		if ( _work is null ) return;
		bool holds = (Input.Down( UseKey ) || Input.Down( "use" )) && _bench.IsValid() && ShopOf( me ) == _bench && CanBuild( me, _work );
		if ( holds && _sinceWork < WorkTime ) return;
		if ( holds ) Build( me, _work.Id, _bench.Plan.Id );
		_work = null;
		_workSound?.Stop( 0.2f );
		_workSound = null;
	}

	const float PartSize = 40, PartsTop = 196;

	/// <summary>The parts that this player has, and how far they are with their work.</summary>
	void DrawParts( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		float x = right - PartSize * unit, y = bottom - (PartsTop + PartSize) * unit;
		foreach ( var (plan, part) in CarriedBy( me ) )
		{
			if ( part.Icon is { } icon ) Picture( hud, mount, icon, new Rect( x, y, PartSize * unit, PartSize * unit ), Color.White );
			else if ( ShowsNote( plan, part ) is { } note ) Write( hud, mount, note, right, y + PartSize / 2 * unit, 20 * unit, Color.White, 1 );
			if ( part.Icon is null ) y -= 24 * unit;
			else x -= (PartSize + PerkGap) * unit;
		}
	}

	static string ShowsNote( BuildPlan plan, BuildPart part ) => $"{plan.Title}: {char.ToUpperInvariant( part.Id[0] )}{part.Id[1..]}";

	/// <summary>How much of the work is done, or null when they don't work.</summary>
	float? WorkDone => _work is null ? null : Math.Clamp( _sinceWork / WorkTime, 0, 1 );
}
