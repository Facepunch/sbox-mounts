using WorldAtWar.Formats;
using Sandbox.Animation;

namespace WorldAtWar;

/// <summary>The ways to hold something that have poses of their own.</summary>
enum Hold { Rifle, Pistol, Launcher, Hands, Grenade }

/// <summary>What the whole body does. Directions come in the order forward, back, left, right.</summary>
enum Pose
{
	Stand, StandAim, Run, RunBack, RunLeft, RunRight, Walk, WalkBack, WalkLeft, WalkRight, Sprint,
	Crouch, CrouchAim, CrouchRun, CrouchRunBack, CrouchRunLeft, CrouchRunRight, Prone, Crawl, CrawlBack, CrawlLeft, CrawlRight,
	Jump, RunJump, Land, RunLand, CrouchToProne, ProneToCrouch, Swim, Climb, Down, BledOut
}

/// <summary>What the arms do on their own. Most have one for standing, one for crouching and one for lying down, in that order.</summary>
enum Gesture
{
	Fire, CrouchFire, ProneFire, SingleFire, CrouchSingleFire, ProneSingleFire, BoltFire, CrouchBoltFire, ProneBoltFire, PumpFire, CrouchPumpFire, PronePumpFire,
	Reload, CrouchReload, ProneReload, LightReload, CrouchLightReload, ProneLightReload,
	Slash, CrouchSlash, ProneSlash, Help, CrouchHelp, ProneHelp, Raise, DownFire, DownReload, DownSlash, Drink
}

/// <summary>Which of the game's player animations go with which hold. The names are from its own script for that, mp/playeranim.script.</summary>
sealed class SurvivorClips( AnimationRig rig, Hold hold, Dictionary<Pose, ZoneAnimation> poses, Dictionary<Gesture, ZoneAnimation> gestures )
{
	public IReadOnlyDictionary<Pose, ZoneAnimation> Poses => poses;
	public IReadOnlyDictionary<Gesture, ZoneAnimation> Gestures => gestures;
	public AnimationRig Rig => rig;

	static string GraphPath( Hold hold ) => $"animations/{AnimationRig.People}/{hold.ToString().ToLowerInvariant()}";
	public Task<Graph> LoadAsync() => SurvivorGraph.LoadPreparedAsync( $"mount://{GameMount.Id}/{GraphPath( hold )}.ag" );

	// In the order of the holds; the first name stands in for those that are missing
	static Dictionary<Pose, string[]> PoseNames => new()
	{
		[Pose.Stand] = ["pb_stand_alert", "pb_stand_alert_pistol", "pb_stand_alert_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin"],
		[Pose.StandAim] = ["pb_stand_ads", "pb_stand_ads_pistol", "pb_stand_ads_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin"],
		[Pose.Run] = ["pb_combatrun_forward_loop", "pb_pistol_run_fast", "pb_walk_forward_rpg_ads", "pb_pistol_run_fast", "pb_combatrun_forward_loop_stickgrenade"],
		[Pose.RunBack] = ["pb_combatrun_back_loop", "pb_combatrun_back_loop_pistol", "pb_walk_back_rpg_ads", "pb_combatrun_back_loop_grenade", "pb_combatrun_back_loop_grenade"],
		[Pose.RunLeft] = ["pb_combatrun_left_loop", "pb_combatrun_left_loop_pistol", "pb_walk_left_rpg_ads", "pb_combatrun_left_loop_grenade", "pb_combatrun_left_loop_grenade"],
		[Pose.RunRight] = ["pb_combatrun_right_loop", "pb_combatrun_right_loop_pistol", "pb_walk_right_rpg_ads", "pb_combatrun_right_loop_grenade", "pb_combatrun_right_loop_grenade"],
		[Pose.Walk] = ["pb_stand_shoot_walk_forward", "pb_combatwalk_forward_loop_pistol", "pb_walk_forward_rpg_ads", "pb_combatwalk_forward_loop_pistol", "pb_combatrun_forward_loop_stickgrenade"],
		[Pose.WalkBack] = ["pb_stand_shoot_walk_back", "pb_combatwalk_back_loop_pistol", "pb_walk_back_rpg_ads", "pb_combatwalk_back_loop_pistol", "pb_combatrun_back_loop_grenade"],
		[Pose.WalkLeft] = ["pb_stand_shoot_walk_left", "pb_combatwalk_left_loop_pistol", "pb_walk_left_rpg_ads", "pb_combatwalk_left_loop_pistol", "pb_combatrun_left_loop_grenade"],
		[Pose.WalkRight] = ["pb_stand_shoot_walk_right", "pb_combatwalk_right_loop_pistol", "pb_walk_right_rpg_ads", "pb_combatwalk_right_loop_pistol", "pb_combatrun_right_loop_grenade"],
		[Pose.Sprint] = ["pb_sprint", "p_sprint_pistol_a", "pb_sprint_rpg", "p_sprint_pistol_a", "pb_sprint"],
		[Pose.Crouch] = ["pb_crouch_alert", "pb_crouch_alert_pistol", "pb_crouch_alert_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin"],
		[Pose.CrouchAim] = ["pb_crouch_ads", "pb_crouch_ads_pistol", "pb_crouch_ads_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin"],
		[Pose.CrouchRun] = ["pb_crouch_run_forward", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_rpg", "pb_crouch_run_forward_grenade", "pb_crouch_run_forward_grenade"],
		[Pose.CrouchRunBack] = ["pb_crouch_run_back", "pb_crouch_run_back_pistol", "pb_crouch_run_back_rpg", "pb_crouch_run_back_grenade", "pb_crouch_run_back_grenade"],
		[Pose.CrouchRunLeft] = ["pb_crouch_run_left", "pb_crouch_run_left_pistol", "pb_crouch_run_left_rpg", "pb_crouch_run_left_grenade", "pb_crouch_run_left_grenade"],
		[Pose.CrouchRunRight] = ["pb_crouch_run_right", "pb_crouch_run_right_pistol", "pb_crouch_run_right_rpg", "pb_crouch_run_right_grenade", "pb_crouch_run_right_grenade"],
		[Pose.Prone] = ["pb_prone_aim", "pb_prone_aim_pistol", "pb_prone_aim_rpg", "pb_prone_aim_pistol", "pb_prone_aim_grenade"],
		[Pose.Crawl] = ["pb_prone_crawl", "pb_prone_pistolcrawl_f", null, "pb_prone_pistolcrawl_f", "pb_prone_grenade_crawl"],
		[Pose.CrawlBack] = ["pb_prone_crawl_back", "pb_prone_pistolcrawl_b", null, "pb_prone_pistolcrawl_b", "pb_prone_grenade_crawl_back"],
		[Pose.CrawlLeft] = ["pb_prone_crawl_left", "pb_prone_pistolcrawl_l", null, "pb_prone_pistolcrawl_l", "pb_prone_grenade_crawl_left"],
		[Pose.CrawlRight] = ["pb_prone_crawl_right", "pb_prone_pistolcrawl_r", null, "pb_prone_pistolcrawl_r", "pb_prone_grenade_crawl_right"],
		[Pose.Jump] = ["pb_standjump_takeoff"],
		[Pose.RunJump] = ["pb_runjump_takeoff"],
		[Pose.Land] = ["pb_standjump_land"],
		[Pose.RunLand] = ["pb_runjump_land"],
		[Pose.CrouchToProne] = ["pb_crouch2prone"],
		[Pose.ProneToCrouch] = ["pb_prone2crouch"],
		[Pose.Swim] = ["p_swim_tread"],
		[Pose.Climb] = ["pb_climbup"],
		[Pose.Down] = ["pb_laststand_idle"],
		[Pose.BledOut] = ["pb_laststand_death"]
	};

	static Dictionary<Gesture, string[]> GestureNames => new()
	{
		[Gesture.Fire] = ["pt_stand_shoot_auto", "pt_stand_shoot_pistol", "pt_stand_shoot_rpg", null, "pt_stand_grenade_throw"],
		[Gesture.CrouchFire] = ["pt_crouch_shoot_auto", "pt_crouch_shoot_pistol", "pt_crouch_shoot_ads", null, "pt_crouch_grenade_throw"],
		[Gesture.ProneFire] = ["pt_prone_shoot_auto", "pt_prone_shoot_pistol", "pt_prone_shoot_rpg", null, "pt_prone_grenade_throw"],
		[Gesture.SingleFire] = ["pt_stand_shoot"],
		[Gesture.CrouchSingleFire] = ["pt_crouch_shoot"],
		[Gesture.ProneSingleFire] = ["pt_prone_shoot"],
		[Gesture.BoltFire] = ["pt_rifle_fire"],
		[Gesture.CrouchBoltFire] = ["pt_crouch_rifle_fire"],
		[Gesture.ProneBoltFire] = ["pt_rifle_fire_prone"],
		[Gesture.PumpFire] = ["pt_stand_shoot_shotgun"],
		[Gesture.CrouchPumpFire] = ["pt_crouch_shoot"],
		[Gesture.PronePumpFire] = ["pt_prone_shoot"],
		[Gesture.Reload] = ["pt_reload_stand_rifle", "pt_reload_stand_pistol", "pt_reload_stand_rpg"],
		[Gesture.CrouchReload] = ["pt_reload_crouch_rifle", "pt_reload_crouch_pistol", "pt_reload_stand_rpg"],
		[Gesture.ProneReload] = ["pt_reload_prone_auto", "pt_reload_prone_pistol", "pt_reload_prone_rpg"],
		[Gesture.LightReload] = ["pt_reload_stand_auto_mp40"],
		[Gesture.CrouchLightReload] = ["pt_reload_stand_auto_mp40"],
		[Gesture.ProneLightReload] = ["pt_reload_prone_auto"],
		[Gesture.Slash] = ["p_knife_stand_rifle_swipe", "pt_melee_pistol_1", "p_knife_stand_bazooka_swipe", "pt_melee_pistol_1", "pt_melee_pistol_1"],
		[Gesture.CrouchSlash] = ["p_knife_crouch_rifle_swipe", "p_knife_crouch_pistol_swipe", "p_knife_crouch_bazooka_swipe", "p_knife_crouch_pistol_swipe", "p_knife_crouch_pistol_swipe"],
		[Gesture.ProneSlash] = ["p_knife_prone_rifle_swipe", "p_knife_prone_pistol_swipe", "p_knife_prone_bazooka_swipe", "p_knife_prone_pistol_swipe", "p_knife_prone_pistol_swipe"],
		[Gesture.Help] = ["p_revive_reviving"],
		[Gesture.CrouchHelp] = ["p_crouch_revive_reviving"],
		[Gesture.ProneHelp] = ["p_prone_revive_reviving"],
		[Gesture.Raise] = ["pt_stand_pullout_pose", "pt_pistol_stand_pullout"],
		[Gesture.DownFire] = ["pt_laststand_fire"],
		[Gesture.DownReload] = ["pt_laststand_reload"],
		[Gesture.DownSlash] = ["p_revive_down_melee_swipe"],
		[Gesture.Drink] = ["p_zombie_perkacola_drink"]
	};

	/// <summary>List the poses for each hold, or nothing when the installation has no players' animations.</summary>
	public static Dictionary<Hold, SurvivorClips> Register( MountContext context, AnimationRig rig )
	{
		Dictionary<T, ZoneAnimation> pick<T>( Dictionary<T, string[]> names, Hold hold ) where T : notnull =>
			names.Select( x => (x.Key, Clip: rig.Get( x.Value.ElementAtOrDefault( (int)hold ) ) ?? rig.Get( x.Value[0] )) ).Where( x => x.Clip is not null ).ToDictionary( x => x.Key, x => x.Clip );

		var all = new Dictionary<Hold, SurvivorClips>();
		foreach ( var hold in Enum.GetValues<Hold>() )
		{
			var clips = new SurvivorClips( rig, hold, pick( PoseNames, hold ), pick( GestureNames, hold ) );
			if ( !clips.Poses.ContainsKey( Pose.Stand ) || clips.Gestures.Count == 0 ) return [];
			context.Add( ResourceType.AnimationGraph, GraphPath( hold ), new SurvivorGraph( clips ) );
			all[hold] = clips;
		}
		return all;
	}

	public void Prepare() => rig.Prepare( poses.Values.Concat( gestures.Values ).Select( x => x.Name ).Distinct() );
}

/// <summary>Legs that go their own way, arms that shoot and reload on top of that, and a back that bends to where the player looks.</summary>
sealed class SurvivorGraph( SurvivorClips clips ) : ResourceLoader<GameMount>
{
	public const string Pose = "pose", Gesture = "gesture", GestureWeight = "gesture_weight", Pitch = "pitch", Yaw = "yaw", Aim = "aim";
	const float Blend = 0.2f, QuickBlend = 0.1f;

	bool _ready;

	/// <summary>Load a graph without holding up the game: its animations are read on a worker thread first.</summary>
	public static async Task<Graph> LoadPreparedAsync( string path )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is SurvivorGraph loader && !loader._ready )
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
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( clips.Rig.SkeletonPath ) );
		// All parameters have to be there before anything that uses them
		var (pose, gesture) = (Names( clips.Poses.Values ), Names( clips.Gestures.Values ));
		var (posing, gesticulating) = (builder.IdParameter( Pose, pose ), builder.IdParameter( Gesture, gesture ));
		var times = pose.Concat( gesture ).Distinct().ToDictionary( x => x, x => builder.FloatParameter( ClipGraph.TimeOf( x ), 0, 1 ) );
		var (weight, pitch, yaw, aim) = (builder.FloatParameter( GestureWeight, 0, 1 ), builder.FloatParameter( Pitch, -90, 90 ), builder.FloatParameter( Yaw, -90, 90 ), builder.FloatParameter( Aim, 0, 1 ));

		var body = Machine( builder, posing, pose, times, Blend ).Build();
		// The states have to know the mask and weight themselves, or the hips jump along for a moment when one makes way for another
		var mask = builder.BoneMask( AnimationRig.ArmsMask );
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
