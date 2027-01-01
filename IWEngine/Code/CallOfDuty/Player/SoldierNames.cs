namespace IWEngine.CallOfDuty;

/// <summary>Which of the game's player animations go with which hold. The names are from its own script for that, mp/playeranim.script.</summary>
static class SoldierNames
{
	public static MoveNames All => new( new( PoseNames.Concat( VaultNames ) ), GestureNames, "bip01 spine", [("bip01 spine2", 1), ("bip01 spine1", 0.6f), ("bip01 spine", 0.3f)] ) { Holds = [Hold.Rifle, Hold.Pistol, Hold.Launcher, Hold.Hands, Hold.Grenade, Hold.Stick, Hold.Heavy, Hold.Glasses], VaultsAtOnce = true };

	/// <summary>Players can't climb over things in the original, but the soldiers of its campaign do: onto platforms, and over walls and fences.</summary>
	static IEnumerable<KeyValuePair<Pose, string[]>> VaultNames => Enumerable.Range( 0, 7 ).Select( x => KeyValuePair.Create( Pose.ClimbUp57 + x, new[] { "climbstation_platform_p" } ) )
		.Concat( new[] { "climb_wall_48", "fenceclimb", "fenceclimb" }.Select( ( x, i ) => KeyValuePair.Create( Pose.VaultHigh + i, new[] { x } ) ) );

	// In the order of the holds; the first name stands in for those that are missing
	static Dictionary<Pose, string[]> PoseNames => new()
	{
		[Pose.Stand] = ["pb_stand_alert", "pb_stand_alert_pistol", "pb_stand_alert", "pb_stand_alert_unarmed", "pb_stand_grenade_idle", "pb_stand_stickgrenade_idle", null, "c_mp_binocular_idle"],
		[Pose.StandAim] = ["pb_stand_ads", "pb_stand_ads_pistol", "pb_stand_ads", "pb_stand_alert_unarmed", "pb_stand_grenade_idle", "pb_stand_stickgrenade_idle", null, "c_mp_binocular_ads"],
		[Pose.Run] = ["pb_combatrun_forward_loop", "pb_combatrun_forward_loop_pistol", "pb_combatrun_forward_loop_heavy", "pb_combatrun_forward_loop_unarmed", "pb_combatrun_forward_loop_stickgrenade", "pb_combatrun_forward_loop_stickgrenade", "c_mp_mg34_run", "c_mp_binocular_sprint"],
		[Pose.RunBack] = ["pb_combatrun_back_loop", "pb_combatrun_back_loop_pistol", null, "pb_combatrun_back_loop_pistol", "pb_combatrun_back_loop_pistol", "pb_combatrun_back_loop_pistol", "c_mg_dp28_run_back", "c_mp_binocular_run_back"],
		[Pose.RunLeft] = ["pb_combatrun_left_loop", "pb_combatrun_left_loop_pistol", null, "pb_combatrun_left_loop_pistol", "pb_combatrun_left_loop_pistol", "pb_combatrun_left_loop_pistol", null, "c_mp_binocular_run_left"],
		[Pose.RunRight] = ["pb_combatrun_right_loop", "pb_combatrun_right_loop_pistol", null, "pb_combatrun_right_loop_pistol", "pb_combatrun_right_loop_pistol", "pb_combatrun_right_loop_pistol", null, "c_mp_binocular_run_right"],
		[Pose.Walk] = ["pb_stand_shoot_walk_forward", "pb_combatwalk_forward_loop_pistol", null, "pb_combatwalk_forward_loop_pistol", "pb_combatwalk_forward_loop_pistol", "pb_combatwalk_forward_loop_pistol", null, "c_mp_binocular_walk"],
		[Pose.WalkBack] = ["pb_stand_shoot_walk_back", "pb_combatwalk_back_loop_pistol", null, "pb_combatwalk_back_loop_pistol", "pb_combatwalk_back_loop_pistol", "pb_combatwalk_back_loop_pistol", null, "c_mp_binocular_walk_back"],
		[Pose.WalkLeft] = ["pb_stand_shoot_walk_left", "pb_combatwalk_left_loop_pistol", null, "pb_combatwalk_left_loop_pistol", "pb_combatwalk_left_loop_pistol", "pb_combatwalk_left_loop_pistol", null, "c_mp_binocular_walk_left"],
		[Pose.WalkRight] = ["pb_stand_shoot_walk_right", "pb_combatwalk_right_loop_pistol", null, "pb_combatwalk_right_loop_pistol", "pb_combatwalk_right_loop_pistol", "pb_combatwalk_right_loop_pistol", null, "c_mp_binocular_walk_right"],
		[Pose.Crouch] = ["pb_crouch_alert", "pb_crouch_alert_pistol", null, "pb_crouch_alert_unarmed", "pb_crouch_grenade_idle", "pb_crouch_stickgrenade_idle", null, "c_mp_binocular_crouch_idle"],
		[Pose.CrouchAim] = ["pb_crouch_ads", "pb_crouch_ads_pistol", null, "pb_crouch_alert_unarmed", "pb_crouch_grenade_idle", "pb_crouch_stickgrenade_idle", null, "c_mp_binocular_crouch_ads_idle"],
		[Pose.CrouchRun] = ["pb_crouch_run_forward", "pb_crouch_run_forward_pistol", null, "pb_crouch_run_forward_unarmed", "pb_crouch_run_forward_grenade", "pb_crouch_run_forward_stickgrenade", null, "c_mp_binocular_crouch_run"],
		[Pose.CrouchRunBack] = ["pb_crouch_run_back", "pb_crouch_run_back_pistol", null, "pb_crouch_run_back_pistol", "pb_crouch_run_back_pistol", "pb_crouch_run_back_pistol", null, "c_mp_binocular_crouch_run_back"],
		[Pose.CrouchRunLeft] = ["pb_crouch_run_left", "pb_crouch_run_left_pistol", null, "pb_crouch_run_left_pistol", "pb_crouch_run_left_pistol", "pb_crouch_run_left_pistol", null, "c_mp_binocular_crouch_run_left"],
		[Pose.CrouchRunRight] = ["pb_crouch_run_right", "pb_crouch_run_right_pistol", null, "pb_crouch_run_right_pistol", "pb_crouch_run_right_pistol", "pb_crouch_run_right_pistol", null, "c_mp_binocular_crouch_run_right"],
		[Pose.Prone] = ["pb_prone_aim", "pb_prone_aim_pistol", null, "pb_prone_aim_pistol", "pb_prone_aim_grenade", "pb_prone_aim_grenade", "c_mp_lmg_prone_ads_idle", "c_mp_binocular_prone_ads_idle"],
		[Pose.Crawl] = ["pb_prone_crawl", "pb_prone_crawl_pistol", null, "pb_prone_crawl_pistol", "pb_prone_grenade_crawl", "pb_prone_grenade_crawl"],
		[Pose.CrawlBack] = ["pb_prone_crawl_back", "pb_prone_crawl_pistol_back", null, "pb_prone_crawl_pistol_back", "pb_prone_grenade_crawl_back", "pb_prone_grenade_crawl_back"],
		[Pose.CrawlLeft] = ["pb_prone_crawl_left", "pb_prone_pistol_crawl_left", null, "pb_prone_pistol_crawl_left", "pb_prone_grenade_crawl_left", "pb_prone_grenade_crawl_left"],
		[Pose.CrawlRight] = ["pb_prone_crawl_right", "pb_prone_pistol_crawl_right", null, "pb_prone_pistol_crawl_right", "pb_prone_grenade_crawl_right", "pb_prone_grenade_crawl_right"],
		[Pose.Jump] = ["pb_standjump_takeoff", "pb_standjump_takeoff_pistol", null, "pb_standjump_takeoff_pistol", "pb_standjump_takeoff_pistol", "pb_standjump_takeoff_pistol"],
		[Pose.RunJump] = ["pb_runjump_takeoff", "pb_runjump_takeoff_pistol", null, "pb_runjump_takeoff_pistol", "pb_runjump_takeoff_pistol", "pb_runjump_takeoff_pistol"],
		[Pose.Land] = ["pb_standjump_land", "pb_standjump_land_pistol", null, "pb_standjump_land_pistol", "pb_standjump_land_pistol", "pb_standjump_land_pistol"],
		[Pose.RunLand] = ["pb_runjump_land", "pb_runjump_land_pistol", null, "pb_runjump_land_pistol", "pb_runjump_land_pistol", "pb_runjump_land_pistol"],
		[Pose.Climb] = ["pb_climbup"],
		[Pose.ClimbDown] = ["pb_climbdown"],
		// Only with empty hands
		[Pose.Sit] = [null, null, null, "c_mp_jeep_driver_idle"],
		[Pose.Drive] = [null, null, null, "c_mp_jeep_driver_drivinga"],
		[Pose.DriveLeft] = [null, null, null, "c_mp_jeep_driver_turnl"],
		[Pose.DriveRight] = [null, null, null, "c_mp_jeep_driver_turnr"],
		[Pose.Ride] = [null, null, null, "c_mp_jeep_passenger_drivinga"],
		[Pose.Gunner] = [null, null, null, "c_mp_jeep_gunner_idle"],
		[Pose.GunnerFire] = [null, null, null, "c_mp_jeep_gunner_firing"],
		[Pose.StandingGunner] = [null, null, null, "pb_standmg42gunner_aim_forward_level"],
		[Pose.StandingGunnerFire] = [null, null, null, "pb_standmg42gunner_fire_forward_level"],
		[Pose.LyingGunner] = [null, null, null, "pb_pronemg42gunner_aim_forward_level"],
		[Pose.LyingGunnerFire] = [null, null, null, "pb_pronemg42gunner_fire_forward_level"]
	};

	static Dictionary<Gesture, string[]> GestureNames => new()
	{
		[Gesture.Fire] = ["pt_stand_shoot_auto", "pt_stand_shoot_pistol", "pt_stand_shoot_ads", null, "pt_stand_grenade_throw", "pt_stand_stickgrenade_throw"],
		[Gesture.CrouchFire] = ["pt_crouch_shoot_auto", "pt_crouch_shoot_pistol", "pt_crouch_shoot_ads", null, "pt_crouch_grenade_throw", "pt_crouch_grenade_throw"],
		[Gesture.ProneFire] = ["pt_prone_shoot_auto", "pt_prone_shoot_pistol", "pt_prone_shoot", null, "pt_prone_grenade_throw", "pt_prone_grenade_throw"],
		[Gesture.SingleFire] = ["pt_stand_shoot"],
		[Gesture.CrouchSingleFire] = ["pt_crouch_shoot"],
		[Gesture.ProneSingleFire] = ["pt_prone_shoot"],
		[Gesture.BoltFire] = ["pt_rifle_fire"],
		[Gesture.CrouchBoltFire] = ["pt_rifle_fire"],
		[Gesture.ProneBoltFire] = ["pt_rifle_fire_prone"],
		[Gesture.Reload] = ["pt_reload_stand_rifle", "pt_reload_stand_pistol", null, null, null, null, "c_mp_mg34_reload_stand", null],
		[Gesture.CrouchReload] = ["pt_reload_crouch_rifle", "pt_reload_crouch_pistol", null, null, null, null, "c_mp_mg34_reload_crouch", null],
		[Gesture.ProneReload] = ["pt_reload_prone_rifle", "pt_reload_prone_pistol", null, null, null, null, "c_mp_mg34_prone_reload", null],
		[Gesture.LightReload] = ["pt_reload_stand_auto"],
		[Gesture.CrouchLightReload] = ["pt_reload_stand_auto"],
		[Gesture.ProneLightReload] = ["pt_reload_prone_auto"],
		[Gesture.Strike] = ["pt_melee_right2left", "pt_melee_pistol_1", null, "pt_melee_pistol_1", "pt_melee_pistol_1", "pt_melee_pistol_1", null, "pt_melee_pistol_1"],
		[Gesture.CrouchStrike] = ["pt_melee_crouch_right2left", "pt_melee_pistol_2", null, "pt_melee_pistol_2", "pt_melee_pistol_2", "pt_melee_pistol_2", null, "pt_melee_pistol_2"],
		[Gesture.ProneStrike] = ["pt_melee_crouch_right2left", "pt_melee_pistol_2", null, "pt_melee_pistol_2", "pt_melee_pistol_2", "pt_melee_pistol_2", null, "pt_melee_pistol_2"],
		[Gesture.Raise] = ["pt_stand_pullout_pose"],
		[Gesture.CrouchRaise] = ["pt_crouch_pullout_pose"],
		[Gesture.ProneRaise] = ["pt_prone_pullout_pose"]
	};
}
