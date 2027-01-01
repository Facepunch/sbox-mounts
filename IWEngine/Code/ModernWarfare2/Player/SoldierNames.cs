namespace IWEngine.ModernWarfare2;

/// <summary>Which of the game's player animations go with which hold. The names are from its own script for that, mp/playeranim.script.</summary>
static class SoldierNames
{
	public static MoveNames All => new( new( PoseNames.Concat( MoveNames.VaultNames() ).Concat( MoveNames.VaultNames( Pose.FastClimbUp57, "_fr" ) ) ), GestureNames, "j_spinelower", [("j_spine4", 1), ("j_spineupper", 0.6f), ("j_spinelower", 0.3f)] )
	{
		Holds = [Hold.Rifle, Hold.Pistol, Hold.Launcher, Hold.Hands, Hold.Grenade, Hold.Pair, Hold.MachineGun, Hold.Shield, Hold.Knife],
		Deaths = DeathNames
	};

	// In the order of the holds; the first name stands in for those that are missing
	static Dictionary<Pose, string[]> PoseNames => new()
	{
		[Pose.Stand] = ["pb_stand_alert", "pb_stand_alert_pistol", "pb_stand_alert_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin", "pb_stand_alert_akimbo", "pb_stand_alert_mg", "pb_stand_alert_shield", "pb_stand_pullout_knife"],
		[Pose.StandAim] = ["pb_stand_ads", "pb_stand_ads_pistol", "pb_stand_ads_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin", "pb_stand_alert_akimbo", "pb_stand_ads_mg", "pb_stand_alert_shield", "pb_stand_pullout_knife"],
		[Pose.Run] = ["pb_combatrun_forward_loop", "pb_pistol_run_fast", "pb_combatrun_forward_rpg", "pb_pistol_run_fast", "pb_combatrun_forward_loop_stickgrenade", "pb_combatrun_forward_akimbo", "pb_combatrun_forward_mg", "pb_combatrun_forward_shield", "pb_pistol_run_fast"],
		[Pose.RunBack] = ["pb_combatrun_back_loop", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_rpg", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_loop_grenade", "pb_combatrun_back_akimbo", "pb_combatrun_back_mg", "pb_combatrun_back_shield", "pb_combatrun_back_loop_pistol"],
		[Pose.RunLeft] = ["pb_combatrun_left_loop", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_rpg", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_loop_grenade", "pb_combatrun_left_akimbo", "pb_combatrun_left_mg", "pb_combatrun_left_shield", "pb_combatrun_left_loop_pistol"],
		[Pose.RunRight] = ["pb_combatrun_right_loop", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_rpg", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_loop_grenade", "pb_combatrun_right_akimbo", "pb_combatrun_right_mg", "pb_combatrun_right_shield", "pb_combatrun_right_loop_pistol"],
		[Pose.Walk] = ["pb_stand_shoot_walk_forward", "pb_combatwalk_forward_loop_pistol", "pb_walk_forward_rpg_ads", "pb_combatwalk_forward_loop_pistol", "pb_combatwalk_forward_loop_pistol", "pb_walk_forward_akimbo", "pb_walk_forward_mg", "pb_walk_forward_shield", "pb_combatwalk_forward_loop_pistol"],
		[Pose.WalkBack] = ["pb_stand_shoot_walk_back", "pb_combatwalk_back_loop_pistol", "pb_walk_back_rpg_ads", "pb_combatwalk_back_loop_pistol", "pb_combatwalk_back_loop_pistol", "pb_walk_back_akimbo", null, "pb_walk_back_shield", "pb_combatwalk_back_loop_pistol"],
		[Pose.WalkLeft] = ["pb_stand_shoot_walk_left", "pb_combatwalk_left_loop_pistol", "pb_walk_left_rpg_ads", "pb_combatwalk_left_loop_pistol", "pb_combatwalk_left_loop_pistol", "pb_walk_left_akimbo", null, "pb_walk_left_shield", "pb_combatwalk_left_loop_pistol"],
		[Pose.WalkRight] = ["pb_stand_shoot_walk_right", "pb_combatwalk_right_loop_pistol", "pb_walk_right_rpg_ads", "pb_combatwalk_right_loop_pistol", "pb_combatwalk_right_loop_pistol", "pb_walk_right_akimbo", null, "pb_walk_right_shield", "pb_combatwalk_right_loop_pistol"],
		[Pose.Crouch] = ["pb_crouch_alert", "pb_crouch_alert_pistol", "pb_crouch_alert_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin", "pb_crouch_alert_akimbo", null, "pb_crouch_alert_shield", "pb_crouch_alert_pistol"],
		[Pose.CrouchAim] = ["pb_crouch_ads", "pb_crouch_ads_pistol", "pb_crouch_ads_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin", "pb_crouch_alert_akimbo", null, "pb_crouch_alert_shield", "pb_crouch_alert_pistol"],
		[Pose.CrouchRun] = ["pb_crouch_run_forward", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_rpg", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_grenade", "pb_crouch_walk_forward_akimbo", null, "pb_crouch_walk_forward_shield", "pb_crouch_run_forward_pistol"],
		[Pose.CrouchRunBack] = ["pb_crouch_run_back", "pb_crouch_run_back_pistol", "pb_crouch_run_back_rpg", "pb_crouch_run_back_pistol", "pb_crouch_run_back_grenade", "pb_crouch_walk_back_akimbo", null, "pb_crouch_walk_back_shield", "pb_crouch_run_back_pistol"],
		[Pose.CrouchRunLeft] = ["pb_crouch_run_left", "pb_crouch_run_left_pistol", "pb_crouch_run_left_rpg", "pb_crouch_run_left_pistol", "pb_crouch_run_left_grenade", "pb_crouch_walk_left_akimbo", null, "pb_crouch_walk_left_shield", "pb_crouch_run_left_pistol"],
		[Pose.CrouchRunRight] = ["pb_crouch_run_right", "pb_crouch_run_right_pistol", "pb_crouch_run_right_rpg", "pb_crouch_run_right_pistol", "pb_crouch_run_right_grenade", "pb_crouch_walk_right_akimbo", null, "pb_crouch_walk_right_shield", "pb_crouch_run_right_pistol"],
		[Pose.Prone] = ["pb_prone_aim", "pb_prone_aim_pistol", "pb_prone_aim_rpg", "pb_prone_aim_pistol", "pb_prone_aim_grenade", "pb_prone_aim_akimbo", null, "pb_prone_aim_pistol", "pb_prone_pullout_knife"],
		[Pose.Crawl] = ["pb_prone_crawl", "pb_prone_crawl_pistol", null, "pb_prone_crawl_pistol", "pb_prone_grenade_crawl", "pb_prone_crawl_akimbo", null, "pb_prone_crawl_pistol", "pb_prone_crawl_pistol"],
		[Pose.CrawlBack] = ["pb_prone_crawl_back", "pb_prone_crawl_pistol_back", null, "pb_prone_crawl_pistol_back", "pb_prone_grenade_crawl_back", "pb_prone_crawl_back_akimbo", null, "pb_prone_crawl_pistol_back", "pb_prone_crawl_pistol_back"],
		[Pose.CrawlLeft] = ["pb_prone_crawl_left", "pb_prone_pistol_crawl_left", null, "pb_prone_pistol_crawl_left", "pb_prone_grenade_crawl_left", "pb_prone_crawl_left_akimbo", null, "pb_prone_pistol_crawl_left", "pb_prone_pistol_crawl_left"],
		[Pose.CrawlRight] = ["pb_prone_crawl_right", "pb_prone_pistol_crawl_right", null, "pb_prone_pistol_crawl_right", "pb_prone_grenade_crawl_right", "pb_prone_crawl_right_akimbo", null, "pb_prone_pistol_crawl_right", "pb_prone_pistol_crawl_right"],
		[Pose.Jump] = ["pb_standjump_takeoff", "pb_standjump_takeoff_pistol", null, "pb_standjump_takeoff_pistol", "pb_standjump_takeoff_pistol"],
		[Pose.RunJump] = ["pb_runjump_takeoff", "pb_runjump_takeoff_pistol", null, "pb_runjump_takeoff_pistol", "pb_runjump_takeoff_pistol"],
		[Pose.Land] = ["pb_standjump_land", "pb_standjump_land_pistol", null, "pb_standjump_land_pistol", "pb_standjump_land_pistol"],
		[Pose.RunLand] = ["pb_runjump_land", "pb_runjump_land_pistol", null, "pb_runjump_land_pistol", "pb_runjump_land_pistol"],
		[Pose.Climb] = ["pb_climbup"],
		[Pose.ClimbDown] = ["pb_climbdown"],
		[Pose.Sprint] = ["pb_sprint", "pb_sprint_pistol", "pb_sprint_rpg", "pb_sprint_pistol", "pb_sprint_pistol", "pb_sprint_akimbo", "pb_sprint_mg", "pb_sprint_shield", "pb_sprint_pistol"],
		[Pose.Down] = ["pb_laststand_idle", null, "pb_laststand_idle_rpg", null, null, "pb_laststand_idle_akimbo", null, "pb_laststand_idle_shield"],
		[Pose.DownCrawl] = ["pb_laststand_crawl", null, "pb_laststand_crawl_rpg", null, null, "pb_laststand_crawl_akimbo", null, "pb_laststand_crawl_shield"],
		[Pose.DownCrawlBack] = ["pb_laststand_crawl_back", null, "pb_laststand_crawl_back_rpg", null, null, "pb_laststand_crawl_back_akimbo", null, "pb_laststand_crawl_back_shield"],
		[Pose.DownCrawlLeft] = ["pb_laststand_crawl_left", null, "pb_laststand_crawl_left_rpg", null, null, "pb_laststand_crawl_left_akimbo", null, "pb_laststand_crawl_left_shield"],
		[Pose.DownCrawlRight] = ["pb_laststand_crawl_right", null, "pb_laststand_crawl_right_rpg", null, null, "pb_laststand_crawl_right_akimbo", null, "pb_laststand_crawl_right_shield"]
	};

	static Dictionary<Gesture, string[]> GestureNames => new()
	{
		[Gesture.Fire] = ["pt_stand_shoot_auto", "pt_stand_shoot_pistol", "pt_stand_shoot_rpg", null, "pt_stand_grenade_throw", "pt_stand_shoot_akimbo", "pt_stand_shoot_mg", "pt_melee_shield", "pt_stand_throw_knife"],
		[Gesture.CrouchFire] = ["pt_crouch_shoot_auto", "pt_crouch_shoot_pistol", "pt_crouch_shoot_ads", null, "pt_crouch_grenade_throw", "pt_crouch_shoot_akimbo", null, "pt_melee_shield", "pt_stand_throw_knife"],
		[Gesture.ProneFire] = ["pt_prone_shoot_auto", "pt_prone_shoot_pistol", "pt_prone_shoot_rpg", null, "pt_prone_grenade_throw", "pt_prone_shoot_akimbo", null, "pt_melee_shield", "pt_prone_throw_knife"],
		[Gesture.SingleFire] = ["pt_stand_shoot"],
		[Gesture.CrouchSingleFire] = ["pt_crouch_shoot"],
		[Gesture.ProneSingleFire] = ["pt_prone_shoot"],
		[Gesture.BoltFire] = ["pt_rifle_fire"],
		[Gesture.CrouchBoltFire] = ["pt_crouch_rifle_fire"],
		[Gesture.ProneBoltFire] = ["pt_rifle_fire_prone"],
		[Gesture.Reload] = ["pt_reload_stand_rifle", "pt_reload_stand_pistol", "pt_reload_stand_rpg", null, null, "pt_reload_stand_akimbo", "pt_reload_stand_mg"],
		[Gesture.CrouchReload] = ["pt_reload_crouch_rifle", "pt_reload_crouch_pistol", "pt_reload_stand_rpg", null, null, "pt_reload_crouch_akimbo"],
		[Gesture.ProneReload] = ["pt_reload_prone_rifle", "pt_reload_prone_pistol", "pt_reload_prone_rpg", null, null, "pt_reload_prone_akimbo"],
		[Gesture.LightReload] = ["pt_reload_stand_auto"],
		[Gesture.CrouchLightReload] = ["pt_reload_crouch_rifle"],
		[Gesture.ProneLightReload] = ["pt_reload_prone_auto"],
		[Gesture.Strike] = ["pt_melee_pistol_1", null, null, null, null, null, null, "pt_melee_shield"],
		[Gesture.CrouchStrike] = ["pt_melee_pistol_2", null, null, null, null, null, null, "pt_melee_shield"],
		[Gesture.ProneStrike] = ["pt_melee_prone_pistol"],
		[Gesture.Raise] = ["pt_stand_pullout_pose", null, null, null, null, null, null, "pt_stand_pullout_shield"],
		[Gesture.CrouchRaise] = ["pt_crouch_pullout_pose"],
		[Gesture.ProneRaise] = ["pt_prone_pullout_pose"],
		[Gesture.DownFire] = ["pt_laststand_fire", null, "pt_laststand_fire_rpg", null, null, "pt_laststand_fire_akimbo"],
		[Gesture.DownReload] = ["pt_laststand_reload", null, "pt_laststand_reload_rpg", null, null, "pt_laststand_reload_akimbo"]
	};

	static string[] DeathNames( Pose pose ) => pose switch
	{
		>= Pose.Down and <= Pose.DownCrawlRight => ["pb_laststand_death"],
		Pose.Stand or Pose.StandAim or (>= Pose.Walk and <= Pose.WalkRight) or (>= Pose.Jump and <= Pose.ClimbDown) => ["pb_stand_death_neckdeath", "pb_stand_death_headchest_topple", "pb_stand_death_frontspin", "pb_stand_death_nervedeath", "pb_stand_death_legs", "pb_stand_death_lowerback", "pb_stand_death_head_collapse", "pb_stand_death_neckdeath_thrash", "pb_stand_death_chest_blowback", "pb_stand_death_chest_spin", "pb_stand_death_shoulder_stumble", "pb_stand_death_head_straight_back", "pb_stand_death_tumbleback", "pb_stand_death_kickup", "pb_stand_death_stumbleforward", "pb_stand_death_leg", "pb_stand_death_leg_kickup", "pb_stand_death_headshot_slowfall", "pb_stand_death_shoulderback"],
		_ => SoldierDeaths.Usual( pose )
	};
}
