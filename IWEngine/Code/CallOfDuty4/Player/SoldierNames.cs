namespace IWEngine.CallOfDuty4;

/// <summary>Which of the game's player animations go with which hold. The names are from its own script for that, mp/playeranim.script.</summary>
static class SoldierNames
{
	public static MoveNames All => new( new( PoseNames.Concat( MoveNames.VaultNames() ) ), GestureNames, "j_spinelower", [("j_spine4", 1), ("j_spineupper", 0.6f), ("j_spinelower", 0.3f)] ) { Path = x => x.Replace( "mp_", "player_" ), KeepsGun = [Pose.ClimbUp27, Pose.ClimbUp21, Pose.VaultLow], LegsOnly = [Pose.ClimbUp27, Pose.ClimbUp21, Pose.VaultLow] };

	// In the order of the holds; the first name stands in for those that are missing
	static Dictionary<Pose, string[]> PoseNames => new()
	{
		[Pose.Stand] = ["pb_stand_alert", "pb_stand_alert_pistol", "pb_stand_alert_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin"],
		[Pose.StandAim] = ["pb_stand_ads", "pb_stand_ads_pistol", "pb_stand_ads_rpg", "pb_stand_alert_pistol", "pb_stand_grenade_pullpin"],
		[Pose.Run] = ["pb_combatrun_forward_loop", "pb_pistol_run_fast", "pb_combatrun_forward_rpg", "pb_pistol_run_fast", "pb_combatrun_forward_loop_stickgrenade"],
		[Pose.RunBack] = ["pb_combatrun_back_loop", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_rpg", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_loop_grenade"],
		[Pose.RunLeft] = ["pb_combatrun_left_loop", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_rpg", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_loop_grenade"],
		[Pose.RunRight] = ["pb_combatrun_right_loop", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_rpg", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_loop_grenade"],
		[Pose.Walk] = ["pb_stand_shoot_walk_forward", "pb_combatwalk_forward_loop_pistol", "pb_walk_forward_rpg_ads", "pb_combatwalk_forward_loop_pistol", "pb_combatwalk_forward_loop_pistol"],
		[Pose.WalkBack] = ["pb_stand_shoot_walk_back", "pb_combatwalk_back_loop_pistol", "pb_walk_back_rpg_ads", "pb_combatwalk_back_loop_pistol", "pb_combatwalk_back_loop_pistol"],
		[Pose.WalkLeft] = ["pb_stand_shoot_walk_left", "pb_combatwalk_left_loop_pistol", "pb_walk_left_rpg_ads", "pb_combatwalk_left_loop_pistol", "pb_combatwalk_left_loop_pistol"],
		[Pose.WalkRight] = ["pb_stand_shoot_walk_right", "pb_combatwalk_right_loop_pistol", "pb_walk_right_rpg_ads", "pb_combatwalk_right_loop_pistol", "pb_combatwalk_right_loop_pistol"],
		[Pose.Crouch] = ["pb_crouch_alert", "pb_crouch_alert_pistol", "pb_crouch_alert_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin"],
		[Pose.CrouchAim] = ["pb_crouch_ads", "pb_crouch_ads_pistol", "pb_crouch_ads_rpg", "pb_crouch_alert_pistol", "pb_crouch_grenade_pullpin"],
		[Pose.CrouchRun] = ["pb_crouch_run_forward", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_rpg", "pb_crouch_run_forward_pistol", "pb_crouch_run_forward_grenade"],
		[Pose.CrouchRunBack] = ["pb_crouch_run_back", "pb_crouch_run_back_pistol", "pb_crouch_run_back_rpg", "pb_crouch_run_back_pistol", "pb_crouch_run_back_grenade"],
		[Pose.CrouchRunLeft] = ["pb_crouch_run_left", "pb_crouch_run_left_pistol", "pb_crouch_run_left_rpg", "pb_crouch_run_left_pistol", "pb_crouch_run_left_grenade"],
		[Pose.CrouchRunRight] = ["pb_crouch_run_right", "pb_crouch_run_right_pistol", "pb_crouch_run_right_rpg", "pb_crouch_run_right_pistol", "pb_crouch_run_right_grenade"],
		[Pose.Prone] = ["pb_prone_aim", "pb_prone_aim_pistol", "pb_prone_aim_rpg", "pb_prone_aim_pistol", "pb_prone_aim_grenade"],
		[Pose.Crawl] = ["pb_prone_crawl", "pb_prone_crawl_pistol", null, "pb_prone_crawl_pistol", "pb_prone_grenade_crawl"],
		[Pose.CrawlBack] = ["pb_prone_crawl_back", "pb_prone_crawl_pistol_back", null, "pb_prone_crawl_pistol_back", "pb_prone_grenade_crawl_back"],
		[Pose.CrawlLeft] = ["pb_prone_crawl_left", "pb_prone_pistol_crawl_left", null, "pb_prone_pistol_crawl_left", "pb_prone_grenade_crawl_left"],
		[Pose.CrawlRight] = ["pb_prone_crawl_right", "pb_prone_pistol_crawl_right", null, "pb_prone_pistol_crawl_right", "pb_prone_grenade_crawl_right"],
		[Pose.Jump] = ["pb_standjump_takeoff", "pb_standjump_takeoff_pistol", null, "pb_standjump_takeoff_pistol", "pb_standjump_takeoff_pistol"],
		[Pose.RunJump] = ["pb_runjump_takeoff", "pb_runjump_takeoff_pistol", null, "pb_runjump_takeoff_pistol", "pb_runjump_takeoff_pistol"],
		[Pose.Land] = ["pb_standjump_land", "pb_standjump_land_pistol", null, "pb_standjump_land_pistol", "pb_standjump_land_pistol"],
		[Pose.RunLand] = ["pb_runjump_land", "pb_runjump_land_pistol", null, "pb_runjump_land_pistol", "pb_runjump_land_pistol"],
		[Pose.Climb] = ["pb_climbup"],
		[Pose.ClimbDown] = ["pb_climbdown"],
		[Pose.Sprint] = ["pb_sprint", "pb_sprint_pistol", "pb_sprint_rpg", "pb_sprint_pistol", "pb_sprint_pistol"]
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
		[Gesture.Reload] = ["pt_reload_stand_rifle", "pt_reload_stand_pistol", "pt_reload_stand_rpg"],
		[Gesture.CrouchReload] = ["pt_reload_crouch_rifle", "pt_reload_crouch_pistol", "pt_reload_stand_rpg"],
		[Gesture.ProneReload] = ["pt_reload_prone_rifle", "pt_reload_prone_pistol", "pt_reload_prone_rpg"],
		[Gesture.LightReload] = ["pt_reload_stand_auto"],
		[Gesture.CrouchLightReload] = ["pt_reload_crouch_rifle"],
		[Gesture.ProneLightReload] = ["pt_reload_prone_auto"],
		[Gesture.Strike] = ["pt_melee_pistol_1"],
		[Gesture.CrouchStrike] = ["pt_melee_pistol_2"],
		[Gesture.ProneStrike] = ["pt_melee_prone_pistol"],
		[Gesture.Raise] = ["pt_stand_pullout_pose"],
		[Gesture.CrouchRaise] = ["pt_crouch_pullout_pose"],
		[Gesture.ProneRaise] = ["pt_prone_pullout_pose"]
	};
}
