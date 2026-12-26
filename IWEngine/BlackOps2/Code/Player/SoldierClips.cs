using BlackOps2.Formats;
using Sandbox.Animation;

namespace BlackOps2;

/// <summary>The ways to hold a weapon that have poses of their own.</summary>
enum Hold { Rifle, Pistol, Launcher, Hands }

/// <summary>What the whole body does. Directions come in the order forward, back, left, right.</summary>
enum Pose
{
	Stand, StandAim, Run, RunBack, RunLeft, RunRight, Walk, WalkBack, WalkLeft, WalkRight, Sprint, LightSprint, HeavySprint,
	Crouch, CrouchAim, CrouchRun, CrouchRunBack, CrouchRunLeft, CrouchRunRight, Prone, ProneAim, Crawl, CrawlBack, CrawlLeft, CrawlRight,
	Dive, DiveLand, Jump, RunJump, Land, RunLand, StandToCrouch, CrouchToStand, CrouchToProne, ProneToCrouch, ProneToStand, TurnLeft, TurnRight, Fall, Climb,
	Down, DownCrawl, DownCrawlBack, DownCrawlLeft, DownCrawlRight, StandToDown, CrouchToDown, ProneToDown, DownToStand, BledOut, Help, CrouchHelp, ProneHelp
}

/// <summary>What the arms do on their own.</summary>
enum Gesture
{
	Fire, CrouchFire, ProneFire, Reload, CrouchReload, ProneReload, ShotgunReload, CrouchShotgunReload, ProneShotgunReload,
	HeavyReload, CrouchHeavyReload, ProneHeavyReload, Raise, ProneRaise, Slash, CrouchSlash, ProneSlash,
	DownFire, DownReload, Drink, PullPin, CrouchPullPin, PronePullPin, Throw, CrouchThrow, ProneThrow
}

/// <summary>Which of the game's player animations go with which hold. The game itself decides that in a script.</summary>
sealed class SoldierClips( AnimationRig rig, Hold hold, Dictionary<Pose, ZoneAnimation> poses, Dictionary<Gesture, ZoneAnimation> gestures )
{
	public const string Skeleton = "animations/soldier/skeleton";

	public IReadOnlyDictionary<Pose, ZoneAnimation> Poses => poses;
	public IReadOnlyDictionary<Gesture, ZoneAnimation> Gestures => gestures;

	static string GraphPath( Hold hold ) => $"animations/soldier/{hold.ToString().ToLowerInvariant()}";
	public Task<Graph> LoadAsync() => SoldierGraph.LoadPreparedAsync( $"mount://{GameMount.Id}/{GraphPath( hold )}.ag" );

	// In the order of the holds; the first name stands in for those that are missing
	static Dictionary<Pose, string[]> PoseNames => new()
	{
		[Pose.Stand] = ["pb_stand_alert", "pb_stand_alert_pistol", "pb_stand_alert_rpg", "pb_knife_stand_idle"],
		[Pose.StandAim] = ["pb_stand_ads", "pb_stand_ads_pistol", "pb_stand_ads_rpg", "pb_knife_stand_idle"],
		[Pose.Run] = ["pb_combatrun_forward_loop", "pb_pistol_run_fast", "pb_combatrun_forward_rpg", "pb_knife_run_forward"],
		[Pose.RunBack] = ["pb_combatrun_back_loop", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_rpg", "pb_knife_run_back"],
		[Pose.RunLeft] = ["pb_combatrun_left_loop", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_rpg", "pb_knife_run_left"],
		[Pose.RunRight] = ["pb_combatrun_right_loop", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_rpg", "pb_knife_run_right"],
		[Pose.Walk] = ["pb_stand_shoot_walk_forward", "pb_combatwalk_forward_loop_pistol", "pb_walk_forward_rpg_ads", "pb_knife_walk_forward"],
		[Pose.WalkBack] = ["pb_stand_shoot_walk_back", "pb_combatwalk_back_loop_pistol", "pb_walk_back_rpg_ads", "pb_knife_walk_back"],
		[Pose.WalkLeft] = ["pb_stand_shoot_walk_left", "pb_combatwalk_left_loop_pistol", "pb_walk_left_rpg_ads", "pb_knife_walk_left"],
		[Pose.WalkRight] = ["pb_stand_shoot_walk_right", "pb_combatwalk_right_loop_pistol", "pb_walk_right_rpg_ads", "pb_knife_walk_right"],
		[Pose.Sprint] = ["pb_sprint", "pb_sprint_pistol", "pb_sprint_rpg", "pb_knife_sprint"],
		[Pose.LightSprint] = ["pb_smg_sprint"],
		[Pose.HeavySprint] = ["pb_lmg_sprint"],
		[Pose.Crouch] = ["pb_crouch_alert", "pb_crouch_alert_pistol", "pb_crouch_alert_rpg", "pb_knife_crouch_idle"],
		[Pose.CrouchAim] = ["pb_crouch_ads", "pb_crouch_ads_pistol", "pb_crouch_ads_rpg", "pb_knife_crouch_idle"],
		[Pose.CrouchRun] = ["pb_crouch_run_forward", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_rpg", "pb_knife_crouch_run_forward"],
		[Pose.CrouchRunBack] = ["pb_crouch_run_back", "pb_crouch_run_back_pistol", "pb_crouch_run_back_rpg", "pb_knife_crouch_run_back"],
		[Pose.CrouchRunLeft] = ["pb_crouch_run_left", "pb_crouch_run_left_pistol", "pb_crouch_run_left_rpg", "pb_knife_crouch_run_left"],
		[Pose.CrouchRunRight] = ["pb_crouch_run_right", "pb_crouch_run_right_pistol", "pb_crouch_run_right_rpg", "pb_knife_crouch_run_right"],
		[Pose.Prone] = ["pb_prone_aim", "pb_prone_aim_pistol", "pb_prone_aim_rpg", "pb_knife_prone_idle"],
		[Pose.ProneAim] = ["pb_prone_aim_ads", "pb_prone_aim_ads_pistol", "pb_prone_aim_rpg", "pb_knife_prone_idle"],
		[Pose.Crawl] = ["pb_prone_crawl", "pb_prone_crawl_pistol", "pb_rpg_prone_crawl_forward", "pb_knife_prone_crawl_forward"],
		[Pose.CrawlBack] = ["pb_prone_crawl_back", "pb_prone_crawl_pistol_back", "pb_rpg_prone_crawl_backward", "pb_knife_prone_crawl_back"],
		[Pose.CrawlLeft] = ["pb_prone_crawl_left", "pb_prone_pistol_crawl_left", "pb_rpg_prone_crawl_left", "pb_knife_prone_crawl_left"],
		[Pose.CrawlRight] = ["pb_prone_crawl_right", "pb_prone_pistol_crawl_right", "pb_rpg_prone_crawl_right", "pb_knife_prone_crawl_right"],
		[Pose.Dive] = ["pb_dive_prone", "pb_dive_prone_pistol", "pb_rpg_dive_prone", "pb_knife_dive_prone"],
		[Pose.DiveLand] = ["pb_dive_prone_land", "pb_pistol_dive_prone_land", "pb_rpg_dive_prone_land", "pb_knife_dive_prone_land"],
		[Pose.Jump] = ["pb_standjump_takeoff", "pb_standjump_takeoff_pistol", "pb_rpg_standjump_takeoff", "pb_knife_standjump_takeoff"],
		[Pose.RunJump] = ["pb_runjump_takeoff", "pb_runjump_takeoff_pistol", "pb_rpg_runjump_takeoff", "pb_knife_runjump_takeoff"],
		[Pose.Land] = ["pb_standjump_land", "pb_standjump_land_pistol", "pb_rpg_standjump_land", "pb_knife_standjump_land"],
		[Pose.RunLand] = ["pb_runjump_land", "pb_runjump_land_pistol", "pb_rpg_runjump_land", "pb_knife_runjump_land"],
		[Pose.StandToCrouch] = ["pb_rifle_stand2crouch", "pb_pistol_stand2crouch"],
		[Pose.CrouchToStand] = ["pb_rifle_crouch2stand", "pb_pistol_crouch2stand"],
		[Pose.CrouchToProne] = ["pb_crouch2prone", "pb_crouch2prone_pistol", "pb_rpg_crouch2prone", "pb_knife_crouch2prone"],
		[Pose.ProneToCrouch] = ["pb_prone2crouch", "pb_prone2crouch_pistol", "pb_rpg_prone2crouch", "pb_knife_prone2crouch"],
		[Pose.ProneToStand] = ["pb_prone2stand", "pb_prone2stand_pistol", null, "pb_knife_prone2stand"],
		[Pose.TurnLeft] = ["pb_turn_90left", "pb_pistol_turn_90left", "pb_rpg_stand_turn90l", "pb_knife_stand_turn_90left"],
		[Pose.TurnRight] = ["pb_turn_90right", "pb_pistol_turn_90right", "pb_rpg_stand_turn90r", "pb_knife_stand_turn_90right"],
		[Pose.Fall] = ["pb_falling_loop"],
		[Pose.Climb] = ["pb_climbup"],
		[Pose.Down] = ["pb_laststand_idle"],
		[Pose.DownCrawl] = ["pb_laststand_crawl_forward"],
		[Pose.DownCrawlBack] = ["pb_laststand_crawl_back"],
		[Pose.DownCrawlLeft] = ["pb_laststand_crawl_left"],
		[Pose.DownCrawlRight] = ["pb_laststand_crawl_right"],
		[Pose.StandToDown] = ["pb_stand2laststand"],
		[Pose.CrouchToDown] = ["pb_crouch2laststand"],
		[Pose.ProneToDown] = ["pb_prone2laststand"],
		[Pose.DownToStand] = ["pb_laststand2stand"],
		[Pose.BledOut] = ["pb_laststand_death"],
		[Pose.Help] = ["p_revive_reviving"],
		[Pose.CrouchHelp] = ["p_crouch_revive_reviving"],
		[Pose.ProneHelp] = ["p_prone_revive_reviving"]
	};

	static Dictionary<Gesture, string[]> GestureNames => new()
	{
		[Gesture.Fire] = ["pt_stand_shoot_auto", "pt_stand_shoot_pistol", "pt_stand_shoot_rpg", "pt_melee_right2left"],
		[Gesture.CrouchFire] = ["pt_crouch_shoot_auto", "pt_crouch_shoot_pistol", "pt_stand_shoot_rpg", "pt_melee_crouch_right2left"],
		[Gesture.ProneFire] = ["pt_prone_shoot_auto", "pt_prone_shoot_pistol", "pt_prone_shoot_rpg", "pt_melee_prone"],
		[Gesture.Reload] = ["pt_reload_stand_rifle", "pt_reload_stand_pistol", "pt_reload_stand_rpg"],
		[Gesture.CrouchReload] = ["pt_reload_crouch_rifle", "pt_reload_crouch_pistol", "pt_reload_stand_rpg"],
		[Gesture.ProneReload] = ["pt_reload_prone_auto", "pt_reload_prone_pistol", "pt_reload_prone_rpg"],
		[Gesture.ShotgunReload] = ["pt_shot_stand_reload"],
		[Gesture.CrouchShotgunReload] = ["pt_shot_crouch_reload"],
		[Gesture.ProneShotgunReload] = ["pt_shot_prone_reload"],
		[Gesture.HeavyReload] = ["pt_lmg_stand_reload"],
		[Gesture.CrouchHeavyReload] = ["pt_lmg_crouch_reload"],
		[Gesture.ProneHeavyReload] = ["pt_lmg_prone_reload"],
		[Gesture.Raise] = ["pt_rifle_stand_raise", "pt_pistol_stand_raise", "pt_rpg_stand_raise"],
		[Gesture.ProneRaise] = ["pt_rifle_prone_raise", "pt_pistol_prone_raise", "pt_rpg_prone_raise"],
		[Gesture.Slash] = ["pt_melee_right2left"],
		[Gesture.CrouchSlash] = ["pt_melee_crouch_right2left"],
		[Gesture.ProneSlash] = ["pt_melee_prone"],
		[Gesture.DownFire] = ["pt_laststand_fire"],
		[Gesture.DownReload] = ["pt_laststand_reload"],
		[Gesture.Drink] = ["p_zombie_perkacola_drink"],
		[Gesture.PullPin] = ["pt_grenade_stand_prime"],
		[Gesture.CrouchPullPin] = ["pt_grenade_crouch_prime"],
		[Gesture.PronePullPin] = ["pt_grenade_prone_prime"],
		[Gesture.Throw] = ["pt_grenade_stand_throw"],
		[Gesture.CrouchThrow] = ["pt_crouch_grenade_throw"],
		[Gesture.ProneThrow] = ["pt_prone_grenade_throw"]
	};

	/// <summary>List the poses for each hold, or nothing when the installation has no players' animations.</summary>
	public static Dictionary<Hold, SoldierClips> Register( MountContext context, AnimationRig rig )
	{
		Dictionary<T, ZoneAnimation> Pick<T>( Dictionary<T, string[]> names, Hold hold ) where T : notnull =>
			names.Select( x => (x.Key, Clip: rig.Get( x.Value.ElementAtOrDefault( (int)hold ) ) ?? rig.Get( x.Value[0] )) ).Where( x => x.Clip is not null ).ToDictionary( x => x.Key, x => x.Clip );

		var all = new Dictionary<Hold, SoldierClips>();
		var listed = new HashSet<string>();
		context.Add( ResourceType.AnimationSkeleton, Skeleton, rig.PeopleSkeleton() );
		foreach ( var hold in Enum.GetValues<Hold>() )
		{
			var clips = new SoldierClips( rig, hold, Pick( PoseNames, hold ), Pick( GestureNames, hold ) );
			if ( !clips.Poses.ContainsKey( Pose.Stand ) ) return [];
			foreach ( var clip in clips.Poses.Values.Concat( clips.Gestures.Values ).Distinct() )
				if ( listed.Add( clip.Name ) ) context.Add( ResourceType.AnimationClip, $"animations/soldier/{clip.Name}", rig.PeopleClip( clip ) );
			context.Add( ResourceType.AnimationGraph, GraphPath( hold ), new SoldierGraph( clips ) );
			all[hold] = clips;
		}
		return all;
	}

	public void Prepare() => rig.Prepare( poses.Values.Concat( gestures.Values ).Select( x => x.Name ).Distinct() );
}

/// <summary>Legs that go their own way, arms that shoot and reload on top of that, and a back that bends to where the player looks.</summary>
sealed class SoldierGraph( SoldierClips clips ) : ResourceLoader<GameMount>
{
	public const string Pose = "pose", Gesture = "gesture", GestureWeight = "gesture_weight", Pitch = "pitch", Yaw = "yaw", Aim = "aim";
	public const string Arms = "arms";
	const float Blend = 0.2f, QuickBlend = 0.1f;

	bool _ready;

	/// <summary>Load a graph without holding up the game: its animations are read on a worker thread first.</summary>
	public static async Task<Graph> LoadPreparedAsync( string path )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is SoldierGraph loader && !loader._ready )
		{
			await GameTask.RunInThreadAsync( loader.Prepare );
			await GameTask.MainThread();
			loader._ready = true;
		}
		return Graph.Load( path );
	}

	void Prepare() => clips.Prepare();

	protected override object Load()
	{
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"mount://{GameMount.Id}/{SoldierClips.Skeleton}.skel" ) );
		// All parameters have to be there before anything that uses them
		var (pose, gesture) = (Names( clips.Poses.Values ), Names( clips.Gestures.Values ));
		var (posing, gesticulating) = (builder.IdParameter( Pose, pose ), builder.IdParameter( Gesture, gesture ));
		var times = pose.Concat( gesture ).ToDictionary( x => x, x => builder.FloatParameter( ClipGraph.TimeOf( x ), 0, 1 ) );
		var (weight, pitch, yaw, aim) = (builder.FloatParameter( GestureWeight, 0, 1 ), builder.FloatParameter( Pitch, -90, 90 ), builder.FloatParameter( Yaw, -90, 90 ), builder.FloatParameter( Aim, 0, 1 ));

		var body = Machine( builder, posing, pose, times, Blend ).Build();
		// The states have to know the mask and weight themselves, or the hips jump along for a moment when one makes way for another
		var mask = builder.BoneMask( Arms );
		var arms = Machine( builder, gesticulating, gesture, times, QuickBlend, mask, weight );
		var layers = builder.Layers( body ).AddLayer( arms, new GraphBuilder.LayerSettings() );
		var look = builder.LookAt( layers, pitch, yaw, new GraphBuilder.LookAtSettings
		{
			ReferenceBone = "tag_origin",
			ReferenceRotation = Rotation.Identity,
			Weight = aim,
			PitchLimit = 80,
			YawLimit = 80,
			Bones = [new( "j_spine4", 1 ), new( "j_spineupper", 0.6f ), new( "j_spinelower", 0.3f )]
		} );
		return builder.Create( look, Path );
	}

	static string[] Names( IEnumerable<ZoneAnimation> animations ) => animations.Select( x => x.Name ).Distinct().ToArray();

	static GraphBuilder.StateMachineBuilder Machine( GraphBuilder builder, GraphBuilder.Node chosen, string[] names, Dictionary<string, GraphBuilder.Node> times, float blend, GraphBuilder.Node mask = null, GraphBuilder.Node weight = null )
	{
		var machine = builder.StateMachine();
		var states = names.Select( x => machine.AddState( builder.TimeControlledClip( Clip.Load( $"mount://{GameMount.Id}/animations/soldier/{x}.anim" ),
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
