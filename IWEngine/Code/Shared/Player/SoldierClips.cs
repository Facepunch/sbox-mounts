using Sandbox.Animation;

namespace IWEngine;

/// <summary>The ways to hold something that have poses of their own.</summary>
enum Hold { Rifle, Pistol, Launcher, Hands, Grenade, Stick, Heavy, Glasses, Pair, MachineGun, Shield, Knife }

enum Stance { Standing, Crouched, Prone, /* Hit, and waiting for help */ Down }

/// <summary>What the whole body does. Directions come in the order forward, back, left, right.</summary>
enum Pose
{
	Stand, StandAim, Run, RunBack, RunLeft, RunRight, Walk, WalkBack, WalkLeft, WalkRight,
	Crouch, CrouchAim, CrouchRun, CrouchRunBack, CrouchRunLeft, CrouchRunRight, Prone, Crawl, CrawlBack, CrawlLeft, CrawlRight,
	Jump, RunJump, Land, RunLand, Climb, ClimbDown, Sprint,
	// Hit, but still fighting from the ground
	Down, DownCrawl, DownCrawlBack, DownCrawlLeft, DownCrawlRight,
	// In vehicles
	Sit, Drive, DriveLeft, DriveRight, Ride, Gunner, GunnerFire,
	// Behind a machine gun of the map
	StandingGunner, StandingGunnerFire, LyingGunner, LyingGunnerFire,
	// Onto something that many inches high, and then over it
	ClimbUp57, ClimbUp51, ClimbUp45, ClimbUp39, ClimbUp33, ClimbUp27, ClimbUp21, VaultHigh, VaultMid, VaultLow,
	// The same for those who are quick at it
	FastClimbUp57, FastClimbUp51, FastClimbUp45, FastClimbUp39, FastClimbUp33, FastClimbUp27, FastClimbUp21, FastVaultHigh, FastVaultMid, FastVaultLow,
	// Only where there are zombies
	CrouchToProne, ProneToCrouch, Swim, BledOut
}

/// <summary>What the arms do on their own. All have one for standing, one for crouching and one for lying down, in that order.</summary>
enum Gesture
{
	Fire, CrouchFire, ProneFire, SingleFire, CrouchSingleFire, ProneSingleFire, BoltFire, CrouchBoltFire, ProneBoltFire,
	Reload, CrouchReload, ProneReload, LightReload, CrouchLightReload, ProneLightReload, Strike, CrouchStrike, ProneStrike, Raise, CrouchRaise, ProneRaise, DownFire, DownReload,
	PumpFire, CrouchPumpFire, PronePumpFire, Help, CrouchHelp, ProneHelp, DownStrike, Drink,
	/// <summary>Keep hold of the gun while the legs do something else.</summary>
	Keep
}

/// <summary>What a game calls its player animations. Each has a name for every one of its <see cref="Holds"/>, or at least for the first.</summary>
/// <param name="ArmsBone">Where the part of the body begins that shoots and reloads.</param>
/// <param name="Back">The three bones that bend to where a soldier looks, and how much.</param>
sealed record MoveNames( Dictionary<Pose, string[]> Poses, Dictionary<Gesture, string[]> Gestures, string ArmsBone, (string Bone, float Share)[] Back )
{
	/// <summary>The ways to hold something that the game has, in the order of the names.</summary>
	public Hold[] Holds { get; init; } = [Hold.Rifle, Hold.Pistol, Hold.Launcher, Hold.Hands, Hold.Grenade];
	/// <summary>The animations of those who die, by what they did last. Null for the usual ones.</summary>
	public Func<Pose, string[]> Deaths { get; init; }
	/// <summary>The animations that say where someone goes who climbs, by the name of what the body does. Null when that says it too.</summary>
	public Func<string, string> Path { get; init; }
	/// <summary>Climbs that leave the gun in the hands, and those of them where the arms do nothing else.</summary>
	public Pose[] KeepsGun { get; init; } = [];
	public Pose[] LegsOnly { get; init; } = [];
	/// <summary>Whether going over something is one animation, from the ground to the ground.</summary>
	public bool VaultsAtOnce { get; init; }

	/// <summary>What later games call their animations for climbing.</summary>
	/// <param name="first">The first pose that they are for, as some have a second set of them.</param>
	public static IEnumerable<KeyValuePair<Pose, string[]>> VaultNames( Pose first = Pose.ClimbUp57, string end = "" ) =>
		new[] { "up_57", "up_51", "up_45", "up_39", "up_33", "up_27", "up_21", "over_high", "over_mid", "over_low" }.Select( ( x, i ) => KeyValuePair.Create( first + i, new[] { $"mp_mantle_{x}{end}" } ) );

	public string NameOf( string[] names, Hold hold ) => names.ElementAtOrDefault( Array.IndexOf( Holds, hold ) );
}

/// <summary>Where someone goes who climbs, as one of the game's animations has it.</summary>
sealed class ClimbPath
{
	const int Looks = 60;
	/// <summary>Some only shift their weight in the end.</summary>
	const float Settled = 3;
	readonly IGameClip _clip;
	readonly float _peakTime;

	/// <summary>Seconds until they have got there. Some run on afterwards.</summary>
	public float Length { get; }
	/// <summary>How far ahead it goes, how high at most and how high in the end.</summary>
	public float Far { get; }
	public float Peak { get; }
	public float End { get; }
	/// <summary>How much of the body's animation is over by then.</summary>
	public float BodyShare { get; }

	public ClimbPath( IGameClip clip, IGameClip body )
	{
		_clip = clip;
		var steps = Enumerable.Range( 0, Looks + 1 ).Select( x => clip.Duration * x / Looks ).Select( x => (Time: x, At: clip.WayAt( x )) ).ToArray();
		var peak = steps.MaxBy( x => x.At.Z );
		// Down again at the same height, or up there and as far as it goes
		var last = steps[^1];
		var end = peak.At.Z > 1 && last.At.Z < 1 ? steps.First( x => x.Time > peak.Time && x.At.Z < 1 ) : steps.First( x => x.Time >= peak.Time && x.At.X >= last.At.X - Settled && MathF.Abs( x.At.Z - last.At.Z ) < 0.5f );
		(Length, Far, Peak, End, _peakTime) = (end.Time, end.At.X, MathF.Max( 0, peak.At.Z ), end.At.Z, peak.Time);
		BodyShare = body.Duration > 0 ? MathF.Min( 1, Length / body.Duration ) : 1;
	}

	/// <summary>How much of the way ahead is done, how high that is, and whether it still goes up.</summary>
	public (float Along, float High, bool IsUp) At( float share )
	{
		var way = _clip.WayAt( share * Length );
		return (Far > 1 ? way.X / Far : share, way.Z, share * Length < _peakTime);
	}
}

/// <summary>Which of a game's player animations go with one hold.</summary>
sealed class SoldierClips( IWMount game, MoveNames names, ClipRig rig, Hold hold, Dictionary<Pose, IGameClip> poses, Dictionary<Gesture, IGameClip> gestures )
{
	/// <summary>Where the climbs go.</summary>
	public IReadOnlyDictionary<Pose, ClimbPath> Paths => field ??= poses.Where( x => PlayerMove.IsVault( x.Key ) ).Select( x => (x.Key, Body: x.Value, Way: rig.Find( names.Path?.Invoke( x.Value.Name ) ) ?? x.Value) )
		.Where( x => x.Way.Duration > 0 && x.Way.WayAt( x.Way.Duration ).X > 1 ).ToDictionary( x => x.Key, x => new ClimbPath( x.Way, x.Body ) );
	public IReadOnlyDictionary<Pose, IGameClip> Poses => poses;
	public IReadOnlyDictionary<Gesture, IGameClip> Gestures => gestures;
	Dictionary<Gesture, IGameClip> _gestures => gestures;
	public ClipRig Rig => rig;
	public MoveNames Names => names;
	/// <summary>Whether soldiers reload with their arms while they hold something like this.</summary>
	public bool Reloads => names.NameOf( names.Gestures[Gesture.Reload], hold ) is not null;

	static string GraphPath( Hold hold ) => $"animations/soldiers/{hold.ToString().ToLowerInvariant()}";
	public Task<Graph> LoadAsync() => ClipGraph.LoadPreparedAsync( $"mount://{game.Ident}/{GraphPath( hold )}.ag" );

	/// <summary>List the poses for each hold, or nothing when the installation has no players' animations.</summary>
	public static Dictionary<Hold, SoldierClips> Register( MountContext context, IWMount game, MoveNames names, ClipRig rig )
	{
		Dictionary<T, IGameClip> pick<T>( Dictionary<T, string[]> from, Hold hold ) where T : notnull =>
			from.Select( x => (x.Key, Clip: rig.Find( names.NameOf( x.Value, hold ) ) ?? rig.Find( x.Value[0] )) ).Where( x => x.Clip is not null ).ToDictionary( x => x.Key, x => x.Clip );

		var all = new Dictionary<Hold, SoldierClips>();
		foreach ( var hold in names.Holds )
		{
			var clips = new SoldierClips( game, names, rig, hold, pick( names.Poses, hold ), pick( names.Gestures, hold ) );
			if ( clips.Poses.TryGetValue( Pose.Stand, out var still ) && names.LegsOnly.Length > 0 ) clips._gestures[Gesture.Keep] = still;
			if ( !clips.Poses.ContainsKey( Pose.Stand ) || clips.Gestures.Count == 0 ) return [];
			context.Add( ResourceType.AnimationGraph, GraphPath( hold ), new SoldierGraph( clips ) );
			all[hold] = clips;
		}
		rig.Register( context, all.Values.SelectMany( x => x.Poses.Values.Concat( x.Gestures.Values ) ).Select( x => x.Name ).Distinct(), names.ArmsBone );
		return all;
	}
}

/// <summary>Legs that go their own way, arms that shoot and reload on top of that, and a back that bends to where the soldier looks.</summary>
sealed class SoldierGraph( SoldierClips clips ) : ResourceLoader<IWMount>, IPrepared
{
	public const string Pose = "pose", Gesture = "gesture", GestureWeight = "gesture_weight", Pitch = "pitch", Yaw = "yaw", Aim = "aim";
	const float Blend = 0.2f, QuickBlend = 0.1f;

	bool _ready;

	public async Task Prepare()
	{
		if ( _ready ) return;
		await GameTask.RunInThreadAsync( () => clips.Rig.Prepare( clips.Poses.Values.Concat( clips.Gestures.Values ) ) );
		await GameTask.MainThread();
		_ready = true;
	}

	protected override object Load()
	{
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( clips.Rig.SkeletonPath ) );
		// All parameters have to be there before anything that uses them
		var (pose, gesture) = (Names( clips.Poses.Values ), Names( clips.Gestures.Values ));
		var (posing, gesticulating) = (builder.IdParameter( Pose, pose ), builder.IdParameter( Gesture, gesture ));
		var times = pose.Concat( gesture ).Distinct().ToDictionary( x => x, x => builder.FloatParameter( ClipGraph.TimeOf( x ), 0, 1 ) );
		var (weight, pitch, yaw, aim) = (builder.FloatParameter( GestureWeight, 0, 1 ), builder.FloatParameter( Pitch, -90, 90 ), builder.FloatParameter( Yaw, -90, 90 ), builder.FloatParameter( Aim, 0, 1 ));

		var body = Machine( builder, posing, pose, times, Blend ).Build();
		// The states have to know the mask and weight themselves, or the hips jump along for a moment when one makes way for another
		var mask = builder.BoneMask( ClipRig.ArmsMask );
		var arms = Machine( builder, gesticulating, gesture, times, QuickBlend, mask, weight );
		var layers = builder.Layers( body ).AddLayer( arms, new GraphBuilder.LayerSettings() );
		var back = clips.Names.Back;
		var look = builder.LookAt( layers, pitch, yaw, new GraphBuilder.LookAtSettings
		{
			ReferenceBone = "tag_origin",
			ReferenceRotation = Rotation.Identity,
			Weight = aim,
			PitchLimit = 80,
			YawLimit = 80,
			Bones = [new( back[0].Bone, back[0].Share ), new( back[1].Bone, back[1].Share ), new( back[2].Bone, back[2].Share )]
		} );
		return builder.Create( look, Path );
	}

	static string[] Names( IEnumerable<IGameClip> animations ) => animations.Select( x => x.Name ).Distinct().ToArray();

	GraphBuilder.StateMachineBuilder Machine( GraphBuilder builder, GraphBuilder.Node chosen, string[] names, Dictionary<string, GraphBuilder.Node> times, float blend, GraphBuilder.Node mask = null, GraphBuilder.Node weight = null )
	{
		var machine = builder.StateMachine();
		var states = names.Select( x => machine.AddState( builder.TimeControlledClip( Clip.Load( clips.Rig.ClipPath( x ) ),
			times[x], new() { SampleRootMotion = false } ), new GraphBuilder.StateMachineBuilder.StateSettings { LayerBoneMask = mask, LayerWeight = weight } ) ).ToArray();
		for ( int to = 0; to < states.Length; to++ )
		{
			var wanted = builder.IdCompare( chosen, names[to] );
			for ( int from = 0; from < states.Length; from++ )
				if ( from != to ) machine.AddTransition( states[from], states[to], wanted, new GraphBuilder.TransitionSettings { Duration = blend } );
		}
		return machine;
	}
}
