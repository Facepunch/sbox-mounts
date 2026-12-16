using System;
using System.Globalization;

namespace Source1.R2;

/// <summary>Weapon-side movement penalty exposed to the Pilot parkour controller.</summary>
internal interface IWeaponMovementModifier
{
	float MoveSpeedScale { get; }
	bool BlocksSprint { get; }
}

/// <summary>Snapshot of Pilot parkour kinematics consumed by weapons, HUDs and first-person viewmodels.</summary>
internal readonly record struct PilotViewPoseState(
	bool Equipped,
	bool Active,
	bool IsOnGround,
	bool IsDucking,
	bool IsSprinting,
	bool IsSliding,
	bool IsWallrunning,
	int WallSide,
	bool IsMantling,
	bool IsZiplining,
	float DuckFraction,
	float SlideBlend,
	float WallrunBlend,
	int JumpSerial,
	int LandSerial,
	int WallkickSerial,
	bool LastJumpWasDouble,
	float LastLandingSpeed,
	float SignedWallrunBlend = 0f,
	int LastWallSide = 0 );

/// <summary>Typed state surface exposed by the Pilot parkour controller for weapons and HUDs.</summary>
internal interface IPilotParkourState
{
	bool Equipped { get; }
	bool IsParkourActive { get; }
	bool BlocksWeaponUse { get; }
	PilotViewPoseState ViewPoseState { get; }
}

/// <summary>
/// Retail multiplayer Pilot movement parameters parsed from scripts/players/mp/pilot_mp.set
/// (#base chain) combined with verified client.dll ConVar defaults.
/// </summary>
internal readonly record struct PilotSettings
{
	internal const string MultiplayerScript = "scripts/players/mp/pilot_mp.set";
	const int MaxBaseChainDepth = 8;

	// Retail sv_gravity = 750, pilot_mp gravityscale = 0.80 -> 600 u/s^2.
	public float WorldGravity { get; init; }
	public float GravityScale { get; init; }
	public float Gravity => WorldGravity * GravityScale;

	// Stand / Sprint / Crouch speeds & hull geometry (pilot_mp.set / pilot_base.set).
	public float WalkSpeed { get; init; }
	public float SprintSpeed { get; init; }
	public float CrouchSpeed { get; init; }
	public float HullWidth { get; init; }
	public float StandHeight { get; init; }
	public float StandViewHeight { get; init; }
	public float CrouchHeight { get; init; }
	public float CrouchViewHeight { get; init; }
	public float ViewModelDuckOffset { get; init; }
	public float SprintViewOffset { get; init; }
	public float SprintStartFastDuration { get; init; }
	public float SprintEndDuration { get; init; }
	public float SprintTiltMaxRoll { get; init; }
	public float StepHeight { get; init; }

	// Jump, coyote grace, air strafing & double jump.
	public float JumpHeight { get; init; }
	public float JumpGracePeriod { get; init; }
	public float AirSpeed { get; init; }
	public float AirAcceleration { get; init; }
	public float DoubleJumpHeight { get; init; }
	public float DoubleJumpMinHeightFraction { get; init; }
	public float DoubleJumpHorzSpeed { get; init; }

	// Wallrun & wallkick (pilot_mp.set + pilot_base.set + client.dll wallrun_* ConVars).
	public float WallrunTimeLimit { get; init; }
	public float WallrunMaxSpeedHorizontal { get; init; }
	public float WallrunMaxSpeedHorizontalBackward { get; init; }
	public float WallrunAccelerateHorizontal { get; init; }
	public float WallrunFriction { get; init; }
	public float WallrunMaxSpeedVertical { get; init; }
	public float WallrunAccelerateVertical { get; init; }
	public float WallrunUpWallBoost { get; init; }
	public float WallrunGravityRampUpTime { get; init; }
	public float WallrunSlipStartTime { get; init; }
	public float WallrunSlipDuration { get; init; }
	public float WallrunSlipVelocity { get; init; }
	public float WallrunNoInputSlipFrac { get; init; }
	public float WallrunUpwardAutoPush { get; init; }
	public float WallrunAllowedWallDist { get; init; }
	public float WallrunAngleChangeMinCos { get; init; }
	public float WallrunRotateMaxRate { get; init; }
	public float WallrunFallAwaySpeed { get; init; }
	public float WallrunSameWallDist { get; init; }
	public float WallrunSameWallDot { get; init; }
	public float WallrunSameWallHeight { get; init; }
	public float WallrunPushAwayFallOffTime { get; init; }
	public float WallrunJumpOutwardSpeed { get; init; }
	public float WallrunJumpUpSpeed { get; init; }
	public float WallrunJumpInputDirSpeed { get; init; }
	public float WallrunRepelTime { get; init; }
	public float WallrunMaxViewTilt { get; init; }
	public float WallrunViewTiltSpeed { get; init; }
	public float WallrunViewTiltPredictTime { get; init; }

	// Slide & slide-hop (pilot_base.set / pilot_mp.set + client.dll slide* defaults).
	public float SlideRequiredStartSpeed { get; init; }
	public float SlideMaxAngleDot { get; init; }
	public float SlideBoostCooldown { get; init; }
	public float SlideSpeedBoost { get; init; }
	public float SlideSpeedBoostCap { get; init; }
	public float SlideAccel { get; init; }
	public float SlideDecel { get; init; }
	public float SlideWantToStopDecel { get; init; }
	public float SlideVelocityDecay { get; init; }
	public float SlideStopSpeed { get; init; }
	public float SlideMaxStopSpeed { get; init; }
	public float SlideJumpMaxSpeed { get; init; }
	public float SlideJumpHeight { get; init; }
	public float SlideFovScale { get; init; }
	public float SlideFovLerpInTime { get; init; }
	public float SlideFovLerpOutTime { get; init; }
	public float SlideViewTiltSide { get; init; }
	public float SlideViewTiltPlayerSpeed { get; init; }
	public float SlideViewTiltIncreaseSpeed { get; init; }
	public float SlideViewTiltDecreaseSpeed { get; init; }

	// Mantle / traversal (client.dll traversal_* defaults).
	public float TraversalCooldown { get; init; }
	public float TraversalViewLerpInDuration { get; init; }
	public float ZiplineSpeed { get; init; }

	// Retail Miles sound event keys from pilot_base.set / pilot_medium.set.
	// Jump/Wallrun Start and End are muted in the retail bank; Jet_Start_1P only has
	// its first layer muted, so its chuff and pitched impact are audible.
	public string SoundFreefallStart1P { get; init; }
	public string SoundFreefallStart3P { get; init; }
	public string SoundFreefallBody1P { get; init; }
	public string SoundFreefallBody3P { get; init; }
	public string SoundJumpJetStart1P { get; init; }
	public string SoundJumpJetStart3P { get; init; }
	public string SoundJumpJetBody1P { get; init; }
	public string SoundJumpJetBody3P { get; init; }
	public string SoundJumpJetBurst1P { get; init; }
	public string SoundJumpJetBurst3P { get; init; }
	public string SoundJumpJetBurstStart1P { get; init; }
	public string SoundJumpJetBurstStart3P { get; init; }
	public string SoundWallrunStart1P { get; init; }
	public string SoundWallrunStart3P { get; init; }
	public string SoundWallrunBody1P { get; init; }
	public string SoundWallrunBody3P { get; init; }
	public string SoundWallrunEnd1P { get; init; }
	public string SoundWallrunEnd3P { get; init; }
	public string SoundWallrunImpact { get; init; }
	public string SoundWallrunFootstep { get; init; }
	public string SoundSlideBoost1P { get; init; }
	public string SoundSlideBoost3P { get; init; }
	public string SoundSlideStart1P { get; init; }
	public string SoundSlideStop1P { get; init; }
	public string SoundGroundImpact { get; init; }
	public string SoundLandDefault { get; init; }
	public string SoundMantleLow { get; init; }
	public string SoundMantleMedium { get; init; }
	public string SoundMantle3P { get; init; }

	/// <summary>Verified retail multiplayer defaults (pilot_mp.set + pilot_base.set + client.dll).</summary>
	public static PilotSettings RetailDefault => new()
	{
		WorldGravity = 750f,
		GravityScale = 0.80f,
		WalkSpeed = 173.5f,
		SprintSpeed = 260f,
		CrouchSpeed = 80f,
		HullWidth = 32f,
		StandHeight = 72f,
		StandViewHeight = 60f,
		CrouchHeight = 47f,
		CrouchViewHeight = 32f,
		ViewModelDuckOffset = -0.75f,
		SprintViewOffset = -6f,
		SprintStartFastDuration = 0.2f,
		SprintEndDuration = 0.15f,
		SprintTiltMaxRoll = 2f,
		StepHeight = 18f,
		JumpHeight = 60f,
		JumpGracePeriod = 0.2f,
		AirSpeed = 60f,
		AirAcceleration = 500f,
		DoubleJumpHeight = 60f,
		DoubleJumpMinHeightFraction = 0.25f, // superjump_min_height_fraction (0x180865670).
		DoubleJumpHorzSpeed = 180f,
		WallrunTimeLimit = 1.75f,
		WallrunMaxSpeedHorizontal = 420f,
		WallrunMaxSpeedHorizontalBackward = 50f,
		WallrunAccelerateHorizontal = 1500f,
		WallrunFriction = 4.0f,
		WallrunMaxSpeedVertical = 225f,
		WallrunAccelerateVertical = 360f,
		WallrunUpWallBoost = 250f,
		WallrunGravityRampUpTime = 1.0f,
		WallrunSlipStartTime = 1.5f,
		WallrunSlipDuration = 1.0f,
		WallrunSlipVelocity = 70f,
		WallrunNoInputSlipFrac = 0.7f,
		WallrunUpwardAutoPush = 0.65f,
		WallrunAllowedWallDist = 13f,
		WallrunAngleChangeMinCos = 0.8f,
		WallrunRotateMaxRate = 3.0f,
		WallrunFallAwaySpeed = 70f,
		WallrunSameWallDist = 100f,
		WallrunSameWallDot = 0.9f,
		WallrunSameWallHeight = 0f,
		WallrunPushAwayFallOffTime = 0.05f,
		WallrunJumpOutwardSpeed = 205f,
		WallrunJumpUpSpeed = 230f,
		WallrunJumpInputDirSpeed = 80f,
		WallrunRepelTime = 0.22f,
		WallrunMaxViewTilt = 15f,
		WallrunViewTiltSpeed = 6.0f,
		WallrunViewTiltPredictTime = 0.25f,
		SlideRequiredStartSpeed = 200f,
		SlideMaxAngleDot = 0.6f,
		SlideBoostCooldown = 2.0f,
		SlideSpeedBoost = 150f,
		SlideSpeedBoostCap = 400f,
		SlideAccel = 50f,
		SlideDecel = 50f,
		SlideWantToStopDecel = 400f,
		SlideVelocityDecay = 0.7f,
		SlideStopSpeed = 125f,
		SlideMaxStopSpeed = 350f,
		SlideJumpMaxSpeed = 350f,
		SlideJumpHeight = 50f,
		SlideFovScale = 1.1f,
		SlideFovLerpInTime = 0.25f,
		SlideFovLerpOutTime = 0.25f,
		SlideViewTiltSide = 15f,
		SlideViewTiltPlayerSpeed = 400f,
		SlideViewTiltIncreaseSpeed = 5f,
		SlideViewTiltDecreaseSpeed = 2.5f,
		TraversalCooldown = 0.5f,
		TraversalViewLerpInDuration = 0.15f,
		ZiplineSpeed = 600f,
		SoundFreefallStart1P = "Jumpjet_Freefall_Start_1P",
		SoundFreefallStart3P = "Jumpjet_Freefall_Start_3P",
		SoundFreefallBody1P = "Jumpjet_Freefall_Body_1P",
		SoundFreefallBody3P = "Jumpjet_Freefall_Body_3P",
		SoundJumpJetStart1P = "Jumpjet_Jump_Start_1P",
		SoundJumpJetStart3P = "Jumpjet_Jump_Start_3P",
		SoundJumpJetBody1P = "Jumpjet_Jump_Body_1P",
		SoundJumpJetBody3P = "Jumpjet_Jump_Body_3P",
		SoundJumpJetBurst1P = "Jumpjet_Jet_Body_1P",
		SoundJumpJetBurst3P = "Jumpjet_Jet_Body_3P",
		SoundJumpJetBurstStart1P = "Jumpjet_Jet_Start_1P",
		SoundJumpJetBurstStart3P = "Jumpjet_Jet_Start_3P",
		SoundWallrunStart1P = "Jumpjet_Wallrun_Start_1P",
		SoundWallrunStart3P = "Jumpjet_Wallrun_Start_3P",
		SoundWallrunBody1P = "Jumpjet_Wallrun_Body_1P",
		SoundWallrunBody3P = "Jumpjet_Wallrun_Body_3P",
		SoundWallrunEnd1P = "Jumpjet_Wallrun_End_1P",
		SoundWallrunEnd3P = "Jumpjet_Wallrun_End_3P",
		SoundWallrunImpact = "wallrun_impact",
		SoundWallrunFootstep = "human_wallrun_default",
		SoundSlideBoost1P = "jumpjet_slide_start_1p",
		SoundSlideBoost3P = "jumpjet_slide_start_3p",
		SoundSlideStart1P = "pilotslide_start_default_1p",
		SoundSlideStop1P = "pilotslide_stop_default_1p",
		SoundGroundImpact = "Pilot.GroundImpact",
		SoundLandDefault = "human_land_default",
		SoundMantleLow = "mantle_lowmantle",
		SoundMantleMedium = "mantle_mediummantle",
		SoundMantle3P = "mantle_3p"
	};

	/// <summary>
	/// Reads scripts/players/mp/pilot_mp.set and its #base chain (at most 8 files), merging parsed keys over
	/// <see cref="RetailDefault"/>. Returns RetailDefault when the mount or entry script is missing.
	/// </summary>
	internal static PilotSettings Load( SourceGameMount mount )
	{
		var settings = RetailDefault;
		if ( mount is null ) return settings;

		var global = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var stand = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var crouch = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		LoadMerged( MultiplayerScript, mount, visited, global, stand, crouch );
		if ( global.Count == 0 && stand.Count == 0 && crouch.Count == 0 ) return settings;

		float GlobalFloat( string key, float fallback, float min, float max ) =>
			TryParseFloat( global, key, out var v ) ? Math.Clamp( v, min, max ) : fallback;
		float StandFloat( string key, float fallback, float min, float max ) =>
			TryParseFloat( stand, key, out var v ) ? Math.Clamp( v, min, max ) : fallback;
		float CrouchFloat( string key, float fallback, float min, float max ) =>
			TryParseFloat( crouch, key, out var v ) ? Math.Clamp( v, min, max ) : fallback;
		string GlobalString( string key, string fallback ) =>
			global.TryGetValue( key, out var v ) && !string.IsNullOrWhiteSpace( v ) ? v : fallback;

		return settings with
		{
			GravityScale = GlobalFloat( "gravityscale", settings.GravityScale, 0.2f, 2f ),
			WalkSpeed = StandFloat( "speed", settings.WalkSpeed, 60f, 600f ),
			SprintSpeed = StandFloat( "sprintspeed", settings.SprintSpeed, 100f, 800f ),
			CrouchSpeed = CrouchFloat( "speed", settings.CrouchSpeed, 30f, 300f ),
			AirSpeed = GlobalFloat( "airSpeed", settings.AirSpeed, 10f, 300f ),
			AirAcceleration = GlobalFloat( "airAcceleration", settings.AirAcceleration, 50f, 2500f ),
			HullWidth = TryParseVectorComponent( stand, "hull_max", 0, out var hw ) ? Math.Clamp( hw * 2f, 16f, 48f ) : settings.HullWidth,
			StandHeight = TryParseVectorComponent( stand, "hull_max", 2, out var sh ) ? Math.Clamp( sh, 40f, 120f ) : settings.StandHeight,
			StandViewHeight = TryParseVectorComponent( stand, "viewheight", 2, out var svh ) ? Math.Clamp( svh, 30f, 100f ) : settings.StandViewHeight,
			CrouchHeight = TryParseVectorComponent( crouch, "hull_max", 2, out var ch ) ? Math.Clamp( ch, 24f, 70f ) : settings.CrouchHeight,
			CrouchViewHeight = TryParseVectorComponent( crouch, "viewheight", 2, out var cvh ) ? Math.Clamp( cvh, 16f, 60f ) : settings.CrouchViewHeight,
			ViewModelDuckOffset = GlobalFloat( "viewmodelDuckOffset", settings.ViewModelDuckOffset, -16f, 16f ),
			SprintViewOffset = GlobalFloat( "sprintViewOffset", settings.SprintViewOffset, -16f, 8f ),
			SprintStartFastDuration = GlobalFloat( "sprintStartFastDuration", settings.SprintStartFastDuration, 0.05f, 1.5f ),
			SprintEndDuration = GlobalFloat( "sprintEndDuration", settings.SprintEndDuration, 0.05f, 1.5f ),
			SprintTiltMaxRoll = GlobalFloat( "sprinttiltMaxRoll", settings.SprintTiltMaxRoll, 0f, 15f ),
			StepHeight = GlobalFloat( "stepheight", settings.StepHeight, 4f, 36f ),
			ZiplineSpeed = GlobalFloat( "ziplineSpeed", settings.ZiplineSpeed, 50f, 1600f ),
			JumpHeight = GlobalFloat( "jumpheight", settings.JumpHeight, 20f, 180f ),
			// Retail 0x1802c7720 supplies zero interpolation power, selecting the minimum endpoint.
			DoubleJumpHeight = GlobalFloat( "superjumpMinHeight", settings.DoubleJumpHeight, 20f, 180f ),
			DoubleJumpHorzSpeed = GlobalFloat( "superjumpHorzSpeed", settings.DoubleJumpHorzSpeed, 0f, 600f ),
			WallrunTimeLimit = GlobalFloat( "wallrun_timeLimit", settings.WallrunTimeLimit, 0.5f, 8f ),
			WallrunMaxSpeedHorizontal = GlobalFloat( "wallrunMaxSpeedHorizontal", settings.WallrunMaxSpeedHorizontal, 200f, 1000f ),
			WallrunMaxSpeedHorizontalBackward = GlobalFloat( "wallrunMaxSpeedHorizontalBackward", settings.WallrunMaxSpeedHorizontalBackward, 0f, 300f ),
			WallrunAccelerateHorizontal = GlobalFloat( "wallrunAccelerateHorizontal", settings.WallrunAccelerateHorizontal, 200f, 5000f ),
			WallrunFriction = GlobalFloat( "wallrunFriction", settings.WallrunFriction, 0.5f, 20f ),
			WallrunMaxSpeedVertical = GlobalFloat( "wallrunMaxSpeedVertical", settings.WallrunMaxSpeedVertical, 50f, 600f ),
			WallrunAccelerateVertical = GlobalFloat( "wallrunAccelerateVertical", settings.WallrunAccelerateVertical, 50f, 2000f ),
			WallrunJumpOutwardSpeed = GlobalFloat( "wallrunJumpOutwardSpeed", settings.WallrunJumpOutwardSpeed, 50f, 600f ),
			WallrunJumpUpSpeed = GlobalFloat( "wallrunJumpUpSpeed", settings.WallrunJumpUpSpeed, 80f, 600f ),
			WallrunJumpInputDirSpeed = GlobalFloat( "wallrunJumpInputDirSpeed", settings.WallrunJumpInputDirSpeed, 0f, 300f ),
			SlideDecel = GlobalFloat( "slidedecel", settings.SlideDecel, 5f, 600f ),
			SlideVelocityDecay = GlobalFloat( "slidevelocitydecay", settings.SlideVelocityDecay, 0.1f, 0.99f ),
			SlideJumpMaxSpeed = GlobalFloat( "slideMaxJumpSpeed", settings.SlideJumpMaxSpeed, 150f, 800f ),
			SlideFovScale = GlobalFloat( "slideFOVScale", settings.SlideFovScale, 1f, 1.35f ),
			SlideFovLerpInTime = GlobalFloat( "slideFOVLerpInTime", settings.SlideFovLerpInTime, 0.05f, 1f ),
			SlideFovLerpOutTime = GlobalFloat( "slideFOVLerpOutTime", settings.SlideFovLerpOutTime, 0.05f, 1f ),
			SoundFreefallStart1P = GlobalString( "sound_freefall_start_1p", settings.SoundFreefallStart1P ),
			SoundFreefallStart3P = GlobalString( "sound_freefall_start_3p", settings.SoundFreefallStart3P ),
			SoundFreefallBody1P = GlobalString( "sound_freefall_body_1p", settings.SoundFreefallBody1P ),
			SoundFreefallBody3P = GlobalString( "sound_freefall_body_3p", settings.SoundFreefallBody3P ),
			SoundJumpJetStart1P = GlobalString( "sound_jumpjet_jump_start_1p", settings.SoundJumpJetStart1P ),
			SoundJumpJetStart3P = GlobalString( "sound_jumpjet_jump_start_3p", settings.SoundJumpJetStart3P ),
			SoundJumpJetBody1P = GlobalString( "sound_jumpjet_jump_body_1p", settings.SoundJumpJetBody1P ),
			SoundJumpJetBody3P = GlobalString( "sound_jumpjet_jump_body_3p", settings.SoundJumpJetBody3P ),
			SoundJumpJetBurst1P = GlobalString( "sound_jumpjet_jet_body_1p", settings.SoundJumpJetBurst1P ),
			SoundJumpJetBurst3P = GlobalString( "sound_jumpjet_jet_body_3p", settings.SoundJumpJetBurst3P ),
			SoundJumpJetBurstStart1P = GlobalString( "sound_jumpjet_jet_start_1p", settings.SoundJumpJetBurstStart1P ),
			SoundJumpJetBurstStart3P = GlobalString( "sound_jumpjet_jet_start_3p", settings.SoundJumpJetBurstStart3P ),
			SoundWallrunStart1P = GlobalString( "sound_jumpjet_wallrun_start_1p", settings.SoundWallrunStart1P ),
			SoundWallrunStart3P = GlobalString( "sound_jumpjet_wallrun_start_3p", settings.SoundWallrunStart3P ),
			SoundWallrunBody1P = GlobalString( "sound_jumpjet_wallrun_body_1p", settings.SoundWallrunBody1P ),
			SoundWallrunBody3P = GlobalString( "sound_jumpjet_wallrun_body_3p", settings.SoundWallrunBody3P ),
			SoundWallrunEnd1P = GlobalString( "sound_jumpjet_wallrun_finish_1p", settings.SoundWallrunEnd1P ),
			SoundWallrunEnd3P = GlobalString( "sound_jumpjet_wallrun_finish_3p", settings.SoundWallrunEnd3P ),
			SoundWallrunImpact = GlobalString( "sound_wallrunImpact", settings.SoundWallrunImpact ),
			SoundGroundImpact = GlobalString( "sound_groundImpact", settings.SoundGroundImpact )
		};
	}

	static void LoadMerged( string path, SourceGameMount mount, HashSet<string> visited,
		Dictionary<string, string> global, Dictionary<string, string> stand, Dictionary<string, string> crouch )
	{
		if ( string.IsNullOrWhiteSpace( path ) || !visited.Add( path ) || visited.Count > MaxBaseChainDepth ) return;
		var text = ReadText( mount, path );
		if ( string.IsNullOrWhiteSpace( text ) ) return;

		var folder = path.Contains( '/' ) ? path[..(path.LastIndexOf( '/' ) + 1)] : string.Empty;
		var tokens = Tokenize( text );
		var index = 0;

		// Process #base directives before applying this file's overrides.
		while ( index + 1 < tokens.Count && tokens[index].Equals( "#base", StringComparison.OrdinalIgnoreCase ) )
		{
			var baseFile = tokens[index + 1].Replace( '\\', '/' );
			var basePath = baseFile.Contains( '/' ) ? baseFile : folder + baseFile;
			LoadMerged( basePath, mount, visited, global, stand, crouch );
			index += 2;
		}

		// Expect root block: "<setname>" { ... }
		if ( index + 1 >= tokens.Count ) return;
		index++; // skip set name
		if ( tokens[index] != "{" ) return;
		index++;

		while ( index < tokens.Count && tokens[index] != "}" )
		{
			var key = tokens[index++];
			if ( index >= tokens.Count ) break;
			if ( tokens[index] == "{" )
			{
				var target = key.Equals( "global", StringComparison.OrdinalIgnoreCase ) ? global
					: key.Equals( "stand", StringComparison.OrdinalIgnoreCase ) ? stand
					: key.Equals( "crouch", StringComparison.OrdinalIgnoreCase ) ? crouch
					: null;
				ReadFlatBlock( tokens, ref index, target );
			}
			else
			{
				index++; // skip top-level scalar value
			}
		}
	}

	static string ReadText( SourceGameMount mount, string path )
	{
		if ( !mount.TryOpenContentFile( path, out var stream ) ) return null;
		using ( stream )
		using ( var reader = new StreamReader( stream ) )
			return reader.ReadToEnd();
	}

	static void ReadFlatBlock( List<string> tokens, ref int index, Dictionary<string, string> target )
	{
		if ( index >= tokens.Count || tokens[index] != "{" ) return;
		index++;
		while ( index < tokens.Count && tokens[index] != "}" )
		{
			var key = tokens[index++];
			if ( index >= tokens.Count ) break;
			if ( tokens[index] == "{" )
			{
				SkipBlock( tokens, ref index );
				continue;
			}
			var value = tokens[index++];
			if ( target is not null ) target[key] = value;
		}
		if ( index < tokens.Count && tokens[index] == "}" ) index++;
	}

	static void SkipBlock( List<string> tokens, ref int index )
	{
		if ( index >= tokens.Count || tokens[index] != "{" ) return;
		var depth = 0;
		while ( index < tokens.Count )
		{
			var tok = tokens[index++];
			if ( tok == "{" ) depth++;
			else if ( tok == "}" && --depth <= 0 ) break;
		}
	}

	static List<string> Tokenize( string text )
	{
		var result = new List<string>( 256 );
		var i = 0;
		while ( i < text.Length )
		{
			var c = text[i];
			if ( char.IsWhiteSpace( c ) ) { i++; continue; }
			if ( c == '/' && i + 1 < text.Length && text[i + 1] == '/' )
			{
				i += 2;
				while ( i < text.Length && text[i] != '\n' ) i++;
				continue;
			}
			if ( c is '{' or '}' ) { result.Add( c.ToString() ); i++; continue; }
			if ( c == '"' )
			{
				var start = ++i;
				while ( i < text.Length && text[i] != '"' ) i++;
				result.Add( text[start..i] );
				if ( i < text.Length ) i++;
				continue;
			}
			var tokenStart = i;
			while ( i < text.Length && !char.IsWhiteSpace( text[i] ) && text[i] is not '{' and not '}' and not '"'
				&& !(text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/') )
				i++;
			result.Add( text[tokenStart..i] );
		}
		return result;
	}

	static bool TryParseFloat( Dictionary<string, string> table, string key, out float value )
	{
		value = 0f;
		return table.TryGetValue( key, out var raw )
			&& float.TryParse( raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value )
			&& float.IsFinite( value );
	}

	static bool TryParseVectorComponent( Dictionary<string, string> table, string key, int axis, out float value )
	{
		value = 0f;
		if ( !table.TryGetValue( key, out var raw ) ) return false;
		var parts = raw.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		return parts.Length == 3
			&& float.TryParse( parts[axis], NumberStyles.Float, CultureInfo.InvariantCulture, out value )
			&& float.IsFinite( value );
	}
}

/// <summary>
/// Pure deterministic physics, camera-tilt and viewmodel-pose rules for Pilot parkour.
/// Ground, air, wallrun and slide motor rules use verified retail evidence.
/// </summary>
internal static class PilotParkourRules
{
	// Retail 0x180202090 wall normal Z acceptance bounds and 0x1801F4370 sv_maxvelocity.
	internal const float WallNormalMinZ = -0.35f;
	internal const float WallNormalMaxZ = 0.7f;
	internal const float WalkableNormalZ = 0.7f;
	internal const float MaxHorizontalSpeed = 12100f;
	internal const float FallCushionTriggerSpeed = 480f;
	internal const float FallCushionMaxLandingSpeed = 440f;

	// Retail 0x180200200 skip_* landing-rejump ConVars.
	internal const float SkipTime = 0.1f;
	internal const float SkipJumpHeightFraction = 0.75f;
	internal const float SkipSpeedRetain = 450f;
	internal const float SkipSpeedReduce = 12f;

	// Retail 0x18020E7E0 / 0x180202090 / 0x180201E50 wallrun ConVars.
	internal const float WallrunAvoidWallTopDecel = 3000f;
	internal const float WalkOffWallrunBlockTime = 0.5f;
	internal const float AutoMantleMaxAngleCos = 0.6427876f; // cos(50 deg): automantle_maxangle_push / view.

	/// <summary>Initial vertical speed to reach <paramref name="height"/> under <paramref name="gravity"/>.</summary>
	internal static float JumpSpeedForHeight( float height, float gravity ) =>
		height > 0f && gravity > 0f ? MathF.Sqrt( 2f * gravity * height ) : 0f;

	/// <summary>Retail 0x1801f8090 / 0x1801f0ac0 ordinary ground friction and acceleration, without obstacle/status modifiers.</summary>
	internal static Vector3 StepGroundVelocity( Vector3 velocity, Vector3 wishVelocity, float acceleration, float deceleration, float dt )
	{
		if ( dt <= 0f ) return velocity;
		var flat = velocity.WithZ( 0 );
		var wish = wishVelocity.WithZ( 0 );
		var wishSpeed = wish.Length;
		var direction = wishSpeed > 0.0001f ? wish / wishSpeed : Vector3.Zero;
		var along = Vector3.Dot( flat, direction );
		var protectedVelocity = Vector3.Zero;
		if ( along > 0f && flat.LengthSquared > 0.0001f )
			protectedVelocity = direction * along * MathF.Min( along * wishSpeed / flat.LengthSquared, 1f );
		var remaining = flat - protectedVelocity;
		var remainingSpeed = remaining.Length;
		if ( remainingSpeed > 0.0001f )
			remaining *= MathF.Max( 0f, remainingSpeed - deceleration * dt ) / remainingSpeed;
		flat = remaining + protectedVelocity;
		if ( wishSpeed > 0.0001f )
			flat = ApplyMovementAcceleration( flat, direction, wishSpeed, acceleration, dt );
		return ClampHorizontal( flat, MaxHorizontalSpeed ).WithZ( velocity.z );
	}

	/// <summary>Retail 0x1801f19a0 air acceleration, including the extra 2 u/s² turn branch above wish speed.</summary>
	internal static Vector3 ApplyAirAcceleration( Vector3 velocity, Vector3 wishDir, float airSpeed, float airAccel, float dt )
	{
		if ( dt <= 0f || wishDir.LengthSquared < 0.0001f ) return velocity;
		var wish = wishDir.WithZ( 0 );
		var dir = wish.Normal;
		var flat = velocity.WithZ( 0 );
		var currentInWish = Vector3.Dot( flat, dir );
		var addSpeed = airSpeed * MathF.Min( wish.Length, 1f ) - currentInWish;
		if ( addSpeed <= 0f )
		{
			var redirected = velocity + dir * (2f * dt); // player_extraairaccelleration default
			if ( redirected.LengthSquared > velocity.LengthSquared )
				redirected *= MathF.Sqrt( velocity.LengthSquared / redirected.LengthSquared );
			return redirected;
		}

		var accelSpeed = MathF.Min( airAccel * dt, addSpeed );
		var next = flat + dir * accelSpeed;
		return next.WithZ( velocity.z );
	}

	/// <summary>
	/// Retail 0x1801f93c0 -> 0x1801f19a0 -> 0x1801f1bd0 -> 0x1801f7410:
	/// half gravity before air acceleration/jump steering, then the second half gravity.
	/// </summary>
	internal static Vector3 StepAirVelocity( Vector3 velocity, Vector3 wishDir, float airSpeed, float airAccel,
		float gravity, float dt, Func<Vector3, Vector3> applyJumpSteering = null )
	{
		if ( dt <= 0f ) return velocity;
		var halfGravity = gravity * dt * 0.5f;
		var v = velocity.WithZ( velocity.z - halfGravity );
		v = ApplyAirAcceleration( v, wishDir, airSpeed, airAccel, dt );
		if ( applyJumpSteering is not null )
			v = applyJumpSteering( v );
		return v.WithZ( v.z - halfGravity );
	}

	/// <summary>
	/// Retail 0x180200200 ordinary superjump, before gravity/collision integration and special surface modifiers.
	/// Jump energy uses world gravity, while the airborne motor applies the separate character gravity scale.
	/// </summary>
	internal static Vector3 ComputeDoubleJumpVelocity( Vector3 velocity, Vector3 wishDir, in PilotSettings settings )
	{
		var height = MathF.Max( settings.DoubleJumpHeight, 0f );
		var fraction = Math.Clamp( settings.DoubleJumpMinHeightFraction, 0f, 1f );
		var remainingHeight = velocity.z >= 0f && settings.WorldGravity > 0f
			? velocity.z * velocity.z / (2f * settings.WorldGravity) : 0f;
		var retainUpwardSpeed = height <= height * fraction + remainingHeight;
		var nextZ = (retainUpwardSpeed ? velocity.z : 0f)
			+ JumpSpeedForHeight( retainUpwardSpeed ? height * fraction : height, settings.WorldGravity );
		var flat = velocity.WithZ( 0 );
		var wish = wishDir.WithZ( 0 );
		if ( wish.LengthSquared > 1f ) wish = wish.Normal;
		var impulse = wish * settings.DoubleJumpHorzSpeed;
		var speed = flat.Length;
		var impulseSpeed = impulse.Length;
		var retained = speed > impulseSpeed ? 1f - impulseSpeed / speed : 0f;
		// Native momentum retention depends on the impulse/current-speed ratio, not a fixed turn fraction.
		// This branch has no 1200 u/s clamp: a high-speed jump must not erase existing momentum.
		return (flat * retained + impulse).WithZ( nextZ );
	}

	/// <summary>Checks whether a surface normal qualifies as a runnable wall (retail 0x180202090 bounds).</summary>
	internal static bool IsValidWallNormal( Vector3 normal ) =>
		normal.LengthSquared > 0.5f && normal.z >= WallNormalMinZ && normal.z <= WallNormalMaxZ;

	/// <summary>Returns +1 when the wall is on the pilot's right, -1 when on the left, 0 if degenerate.</summary>
	internal static float WallSide( Vector3 lookForward, Vector3 wallNormal )
	{
		var fwd = lookForward.WithZ( 0 );
		var n = wallNormal.WithZ( 0 );
		if ( fwd.LengthSquared < 0.0001f || n.LengthSquared < 0.0001f ) return 0f;
		// Cross(Up, Forward) = Left in s&box (X forward, Y left, Z up).
		// Wall on RIGHT -> wallNormal points LEFT -> Dot(Left, wallNormal) > 0 -> +1.
		var left = Vector3.Cross( Vector3.Up, fwd.Normal );
		var dot = Vector3.Dot( left, n.Normal );
		return dot >= 0f ? 1f : -1f;
	}

	/// <summary>Computes unit horizontal tangent along the wall aligned with travel/look direction.</summary>
	internal static Vector3 WallTangent( Vector3 wallNormal, Vector3 referenceDirection )
	{
		var n = wallNormal.WithZ( 0 );
		if ( n.LengthSquared < 0.0001f ) return Vector3.Forward;
		n = n.Normal;
		var tangent = new Vector3( -n.y, n.x, 0f );
		var refFlat = referenceDirection.WithZ( 0 );
		if ( refFlat.LengthSquared > 0.0001f && Vector3.Dot( tangent, refFlat ) < 0f )
			tangent = -tangent;
		return tangent;
	}

	/// <summary>
	/// Prevents reattaching onto the same wall plane right after jumping off (retail 0x180202090 + 0x1801F0C60).
	/// Active same-wall repel blocks the matching wall plane at any height without blocking other walls.
	/// </summary>
	internal static bool IsSameWallBlocked( bool hasPreviousWall, Vector3 prevNormal, Vector3 prevPos,
		Vector3 candidateNormal, Vector3 candidatePos, in PilotSettings settings, bool sameWallRepelActive = false )
	{
		if ( !hasPreviousWall ) return false;
		var prevFlat = prevNormal.WithZ( 0 );
		var candFlat = candidateNormal.WithZ( 0 );
		if ( prevFlat.LengthSquared < 0.0001f || candFlat.LengthSquared < 0.0001f ) return false;
		if ( Vector3.Dot( prevFlat.Normal, candFlat.Normal ) <= settings.WallrunSameWallDot ) return false;
		if ( sameWallRepelActive ) return true;

		var distSq = (candidatePos - prevPos).WithZ( 0 ).LengthSquared;
		if ( distSq <= settings.WallrunSameWallDist * settings.WallrunSameWallDist )
			return candidatePos.z >= prevPos.z + settings.WallrunSameWallHeight - 12f;

		return false;
	}

	/// <summary>
	/// Retail 0x18020e6f0: ordinary wallrun gravity ramps linearly to full gravity.
	/// Input-dependent slipping affects friction and upward propulsion, not this multiplier.
	/// </summary>
	internal static float WallrunGravityFraction( float elapsed, in PilotSettings settings )
	{
		return settings.WallrunGravityRampUpTime > 0f
			? Math.Clamp( elapsed / settings.WallrunGravityRampUpTime, 0f, 1f )
			: 1f;
	}

	/// <summary>Initial velocity upon attaching to a wall (retail 0x18020b390 upward wall boost + wall plane projection).</summary>
	internal static Vector3 ComputeWallrunStartVelocity( Vector3 velocity, Vector3 wallNormal, in PilotSettings settings )
	{
		var normal = wallNormal.Normal;
		var wallUp = (Vector3.Up - normal * normal.z).Normal;
		var upward = Vector3.Dot( velocity, wallUp );
		if ( upward < settings.WallrunUpWallBoost )
			velocity += wallUp * (settings.WallrunUpWallBoost - MathF.Max( upward, 0f ));
		// 0x18020cc30 projects onto the actual wall plane; it does not convert impact speed into travel speed.
		return ClampHorizontal( velocity - normal * Vector3.Dot( velocity, normal ), MaxHorizontalSpeed );
	}

	/// <summary>
	/// Retail 0x18020e7e0 push-away check: returns true when world wish direction points away from the wall
	/// (Dot(wishDir, wallNormal) > 0.7, ~45.6 deg), whether from looking away with W or strafing away.
	/// </summary>
	internal static bool IsPushingAwayFromWall( Vector3 wishDir, Vector3 wallNormal )
	{
		var normalFlat = wallNormal;
		var wishFlat = wishDir.WithZ( 0 );
		if ( normalFlat.LengthSquared < 0.0001f || wishFlat.LengthSquared < 0.01f ) return false;
		return Vector3.Dot( wishFlat, normalFlat.Normal ) > 0.7f;
	}

	/// <summary>
	/// Retail 0x1802068c0 angular rate cap (wallrun_rotateMaxRate = 3.0 rad/s): rotates current wall normal
	/// toward target normal by at most maxRateRadPerSec * dt so tight pillars cannot trap the pilot in orbit.
	/// </summary>
	internal static Vector3 RotateWallNormal( Vector3 currentNormal, Vector3 targetNormal, float maxRateRadPerSec, float dt )
	{
		var cur = currentNormal;
		var tgt = targetNormal;
		if ( cur.LengthSquared < 0.0001f ) return tgt.LengthSquared > 0.0001f ? tgt.Normal : Vector3.Forward;
		if ( tgt.LengthSquared < 0.0001f || dt <= 0f || maxRateRadPerSec <= 0f ) return cur.Normal;

		cur = cur.Normal;
		tgt = tgt.Normal;
		var maxAngle = MathF.Min( maxRateRadPerSec * dt, MathF.PI );
		var dot = Math.Clamp( Vector3.Dot( cur, tgt ), -1f, 1f );
		if ( dot >= MathF.Cos( maxAngle ) )
			return tgt;

		var toward = tgt - cur * dot;
		if ( toward.LengthSquared < 0.0001f )
			toward = Vector3.Cross( cur, MathF.Abs( cur.z ) < 0.9f ? Vector3.Up : Vector3.Forward );
		return (cur * MathF.Cos( maxAngle ) + toward.Normal * MathF.Sin( maxAngle )).Normal;
	}

	/// <summary>
	/// Retail 0x18020cc30 wall-relative input basis. W into a wall drives upward; S may reverse along it.
	/// Source's positive sidemove is right, whereas s&box raw input Y is left.
	/// </summary>
	internal static Vector3 ComputeWallrunWish( Vector3 rawInput, Rotation eyes, Vector3 wallNormal,
		in PilotSettings settings, out bool isIdle )
	{
		var normal = wallNormal.Normal;
		Vector3 forward, right;
		if ( MathF.Abs( Vector3.Dot( eyes.Right, normal ) ) < 0.7f )
		{
			forward = Vector3.Cross( normal, eyes.Right ).Normal;
			right = Vector3.Cross( forward, normal );
		}
		else
		{
			right = Vector3.Cross( eyes.Forward, normal ).Normal;
			forward = Vector3.Cross( normal, right );
		}
		var tangent = new Vector3( normal.y, -normal.x, 0f ).Normal;
		var alignment = Vector3.Dot( forward, tangent );
		var sideInput = -rawInput.y;
		var side = sideInput + MathF.Max( rawInput.x, 0f ) * alignment * settings.WallrunUpwardAutoPush;
		var ahead = rawInput.x * (1f + MathF.Max( alignment * sideInput, 0f ));
		if ( right.z < -0.01f && side > 0f || right.z > 0.01f && side < 0f ) side = 0f;
		isIdle = MathF.Abs( ahead ) < 0.1f && MathF.Abs( side ) < 0.1f;
		var wish = forward * ahead + right * side;
		return wish - normal * Vector3.Dot( wish, normal );
	}

	/// <summary>Retail 0x1801f0ac0 acceleration, including its total-speed energy limit.</summary>
	internal static Vector3 ApplyMovementAcceleration( Vector3 velocity, Vector3 direction, float wishSpeed, float acceleration, float dt )
	{
		var addSpeed = wishSpeed - Vector3.Dot( velocity, direction );
		if ( addSpeed <= 0f || dt <= 0f ) return velocity;
		var maxSpeedSquared = MathF.Max( velocity.LengthSquared, wishSpeed * wishSpeed );
		var next = velocity + direction * MathF.Min( addSpeed, acceleration * dt );
		if ( next.LengthSquared > maxSpeedSquared )
			next *= MathF.Sqrt( maxSpeedSquared / next.LengthSquared );
		return next;
	}

	/// <summary>
	/// Ordinary retail wallrun: half gravity, wall-plane projection, full friction, vertical then horizontal
	/// acceleration, and half gravity. Slipping preserves downward velocity lost to friction and reduces lift.
	/// </summary>
	internal static Vector3 StepWallrunVelocity( Vector3 velocity, Vector3 wallNormal, Vector3 rawInput, Rotation eyes,
		float elapsed, in PilotSettings settings, float dt )
	{
		if ( dt <= 0f ) return velocity;
		var normal = wallNormal.Normal;
		var halfGravity = settings.Gravity * WallrunGravityFraction( elapsed, settings ) * dt * 0.5f;
		velocity.z -= halfGravity;
		velocity -= normal * Vector3.Dot( velocity, normal );
		var wish = ComputeWallrunWish( rawInput, eyes, normal, settings, out var isIdle );
		var slip = settings.WallrunSlipDuration > 0f
			? Math.Clamp( (elapsed - settings.WallrunSlipStartTime) / settings.WallrunSlipDuration, 0f, 1f )
			: elapsed >= settings.WallrunSlipStartTime ? 1f : 0f;
		if ( isIdle ) slip = MathF.Max( slip, settings.WallrunNoInputSlipFrac );

		var beforeFrictionZ = velocity.z;
		velocity *= MathF.Max( 0f, 1f - settings.WallrunFriction * dt );
		if ( beforeFrictionZ < 0f ) velocity.z = float.Lerp( velocity.z, beforeFrictionZ, slip );
		if ( MathF.Abs( wish.z ) > 0.0001f )
			velocity = ApplyMovementAcceleration( velocity, Vector3.Up * MathF.Sign( wish.z ),
				MathF.Min( MathF.Abs( wish.z ), 1f ) * settings.WallrunMaxSpeedVertical,
				settings.WallrunAccelerateVertical * (1f - slip), dt );
		var horizontal = wish.WithZ( 0 );
		if ( horizontal.LengthSquared > 0.0001f )
		{
			var direction = horizontal.Normal;
			var speed = Vector3.Dot( direction, eyes.Forward ) <= -0.6f
				? settings.WallrunMaxSpeedHorizontalBackward : settings.WallrunMaxSpeedHorizontal;
			velocity = ApplyMovementAcceleration( velocity, direction, MathF.Min( horizontal.Length, 1f ) * speed,
				settings.WallrunAccelerateHorizontal, dt );
		}
		velocity.z -= halfGravity;
		velocity -= normal * Vector3.Dot( velocity, normal );
		return ClampHorizontal( velocity, MaxHorizontalSpeed );
	}

	internal static float AdvanceWallPushAwayTime( float elapsed, bool previouslyPushing, float dt ) =>
		previouslyPushing ? elapsed + MathF.Max( 0f, dt ) : 0f;

	/// <summary>
	/// Retail 0x18020E7E0 top-edge check: when ascending with no runnable wall at origin.z + 32,
	/// bleed upward velocity at 3 * wallrun_avoid_wall_top_decel (3000) so the pilot levels off.
	/// </summary>
	internal static Vector3 ClampWallrunTopEdgeVelocity( Vector3 velocity, float decel, float dt )
	{
		if ( velocity.z <= 0f || decel <= 0f || dt <= 0f ) return velocity;
		return velocity.WithZ( MathF.Max( velocity.z - 3f * decel * dt, 0f ) );
	}

	/// <summary>
	/// Retail 0x1801F3160 StayOnWall pull distance: when wallrunning without outward jump velocity,
	/// pull the hull flush along -wallNormal if a runnable wall is found within StepHeight and angle bounds.
	/// </summary>
	internal static float ComputeWallStickPullDistance( float hitDistance, float hitFraction, bool startedSolid,
		Vector3 currentNormal, Vector3 hitNormal, Vector3 velocity, in PilotSettings settings, float standoff = 0.25f )
	{
		if ( startedSolid || hitFraction <= 0f || hitFraction >= 1f ) return 0f;
		if ( currentNormal.LengthSquared < 0.5f || hitNormal.LengthSquared < 0.5f ) return 0f;
		var cur = currentNormal.Normal;
		var tgt = hitNormal.Normal;
		if ( Vector3.Dot( velocity, cur ) > 1f ) return 0f;
		if ( Vector3.Dot( cur, tgt ) < settings.WallrunAngleChangeMinCos ) return 0f;
		var pull = hitDistance - MathF.Max( 0f, standoff );
		return pull > 0.05f ? pull : 0f;
	}

	/// <summary>
	/// Strips adapter/physics outward normal velocity (HugVelocity or seam depenetration bounce)
	/// accumulated during s&box physics steps before applying a wallkick impulse.
	/// </summary>
	internal static Vector3 StripOutwardWallVelocity( Vector3 velocity, Vector3 wallNormal )
	{
		if ( wallNormal.LengthSquared < 0.0001f ) return velocity;
		var n = wallNormal.Normal;
		var outward = Vector3.Dot( velocity, n );
		return outward > 0f ? velocity - n * outward : velocity;
	}

	/// <summary>
	/// Ensures passive wall detachment imparts at most fallAwaySpeed outward without stacking
	/// on top of an existing physics bounce along the wall normal.
	/// </summary>
	internal static Vector3 ApplyWallFallAwayVelocity( Vector3 velocity, Vector3 wallNormal, float fallAwaySpeed )
	{
		if ( wallNormal.LengthSquared < 0.0001f || fallAwaySpeed <= 0f ) return velocity;
		var n = wallNormal.Normal;
		var outward = Vector3.Dot( velocity, n );
		var add = MathF.Max( 0f, fallAwaySpeed - MathF.Max( outward, 0f ) );
		return velocity + n * add;
	}

	/// <summary>Retail 0x180201170: add outward/input impulse, then supplement upward speed.</summary>
	internal static Vector3 ComputeWallkickVelocity( Vector3 velocity, Vector3 wallNormal, Vector3 wishDir,
		Vector3 eyeForward, in PilotSettings settings )
	{
		var n = wallNormal;
		n = n.LengthSquared > 0.0001f ? n.Normal : Vector3.Forward;
		var input = wishDir.WithZ( 0 );
		if ( input.LengthSquared > 1f ) input = input.Normal;
		var impulse = input * settings.WallrunJumpInputDirSpeed;
		var inwardFacing = MathF.Min( Vector3.Dot( n, eyeForward.WithZ( 0 ).Normal ), 0f );
		var inwardInput = MathF.Min( Vector3.Dot( n, input ), 0f );
		var outwardSpeed = settings.WallrunJumpOutwardSpeed * (1f - inwardFacing * inwardInput * 0.8f);
		impulse += n * MathF.Max( 0f, outwardSpeed - Vector3.Dot( impulse, n ) );
		var next = velocity + impulse;
		if ( next.z < settings.WallrunJumpUpSpeed )
			next.z = MathF.Min( settings.WallrunJumpUpSpeed, next.z + settings.WallrunJumpUpSpeed * 1.5f );
		return ClampHorizontal( next, MaxHorizontalSpeed );
	}

	/// <summary>
	/// Retail 0x18020af70: require horizontal speed; an already-grounded start also requires forward input.
	/// Landing calls this before assigning the ground entity, bypassing the input-facing gate (0x1801fa160).
	/// </summary>
	internal static bool CanStartSlide( Vector3 horizontalVelocity, Vector3 lookForward, Vector3 wishDir,
		bool isLanding, in PilotSettings settings )
	{
		var flat = horizontalVelocity.WithZ( 0 );
		var speedSq = flat.LengthSquared;
		if ( speedSq < settings.SlideRequiredStartSpeed * settings.SlideRequiredStartSpeed ) return false;
		if ( isLanding ) return true;
		var fwd = lookForward.WithZ( 0 );
		if ( fwd.LengthSquared < 0.0001f ) return false;
		return Vector3.Dot( wishDir.WithZ( 0 ), fwd.Normal ) >= settings.SlideMaxAngleDot;
	}

	/// <summary>Applies retail slide initiation boost (0x18020af70: min(speed + 150, 400) when off cooldown).</summary>
	internal static (Vector3 Velocity, bool Boosted) ApplySlideBoost( Vector3 velocity, bool canBoost, in PilotSettings settings )
	{
		if ( !canBoost ) return (velocity, false);
		var flat = velocity.WithZ( 0 );
		var speed = flat.Length;
		if ( speed < 1f ) return (velocity, false);
		var boosted = MathF.Min( speed + settings.SlideSpeedBoost, settings.SlideSpeedBoostCap );
		if ( boosted <= speed ) return (velocity, false);
		return (ClampHorizontal( flat * (boosted / speed), MaxHorizontalSpeed ).WithZ( velocity.z ), true);
	}

	/// <summary>
	/// Ordinary retail slide: half slope gravity, fixed deceleration and per-second retention,
	/// steering through the shared acceleration rule, then half slope gravity.
	/// </summary>
	internal static (Vector3 Velocity, bool ShouldContinue) StepSlideVelocity( Vector3 velocity, Vector3 groundNormal,
		Vector3 wishDir, bool wantsStop, in PilotSettings settings, float dt, float maxWishSpeed )
	{
		var flat = velocity.WithZ( 0 );
		var n = groundNormal.LengthSquared > 0.5f ? groundNormal.Normal : Vector3.Up;
		var step = MathF.Max( dt, 0f );
		// 0x1801f93c0 / 0x1801f7410: the ground-normal correction in each half-gravity step.
		var halfSlope = n.WithZ( 0 ) * (settings.Gravity * n.z * step * 0.5f);
		flat += halfSlope;
		var speed = flat.Length;
		var wish = wishDir.WithZ( 0 );
		var along = Vector3.Dot( wish, flat );
		var steering = wish;
		if ( along > 0f && flat.LengthSquared > 0.0001f )
			steering -= flat * (along / flat.LengthSquared);

		// 0x1801fcf10: reverse input brakes even while crouch is held. It is not just an uncrouch flag.
		var decel = wantsStop || along < 0f ? settings.SlideWantToStopDecel : settings.SlideDecel;
		var decayed = MathF.Max( 0f, speed - decel * step ) * MathF.Pow( settings.SlideVelocityDecay, step );
		var nextFlat = speed > 0.0001f ? flat * (decayed / speed) : Vector3.Zero;
		if ( steering.LengthSquared > 0.0001f )
		{
			// 0x18020cc30: keep reverse input, remove only its forward component, and do not amplify lateral input.
			nextFlat = ApplyMovementAcceleration( nextFlat, steering.Normal,
				MathF.Min( steering.Length, 1f ) * MathF.Max( maxWishSpeed, 0f ), settings.SlideAccel, step );
		}
		var nextSpeed = nextFlat.Length;
		var keepSliding = nextSpeed >= settings.SlideStopSpeed && (!wantsStop || nextSpeed >= settings.SlideMaxStopSpeed);
		// Native exits a slow slide before FinishGravity; an ended slide receives no second slope impulse.
		nextFlat = ClampHorizontal( nextFlat + (keepSliding ? halfSlope : Vector3.Zero), MaxHorizontalSpeed );
		return (nextFlat.WithZ( velocity.z ), keepSliding);
	}

	internal const float SlideEarlyJumpCancelWindow = 0.4f;
	internal const float SlideJumpFloorSpeedFraction = 0.85f;

	/// <summary>
	/// Retail 0x180200200 ground/slide jump impulse: applies skip_* height/speed adjustments when jumping
	/// within skip_time (0.1s) of landing, then adds sqrt(2 * sv_gravity * jumpHeight) along groundNormal.
	/// </summary>
	internal static Vector3 ComputeGroundJumpVelocity( Vector3 velocity, Vector3 groundNormal, float jumpHeight,
		bool isSkipping, in PilotSettings settings )
	{
		var next = velocity;
		var effectiveHeight = MathF.Max( jumpHeight, 0f );
		if ( isSkipping )
		{
			effectiveHeight *= SkipJumpHeightFraction;
			var flatSq = next.x * next.x + next.y * next.y;
			if ( flatSq > SkipSpeedRetain * SkipSpeedRetain )
			{
				var flatSpeed = MathF.Sqrt( flatSq );
				var scale = MathF.Max( SkipSpeedRetain, flatSpeed - SkipSpeedReduce ) / flatSpeed;
				next = new Vector3( next.x * scale, next.y * scale, next.z );
			}
		}

		var normal = groundNormal.LengthSquared > 0.5f ? groundNormal.Normal : Vector3.Up;
		var jumpSpeed = JumpSpeedForHeight( effectiveHeight, settings.WorldGravity );
		next += normal * jumpSpeed;
		return ClampHorizontal( next, MaxHorizontalSpeed );
	}

	/// <summary>
	/// Retail 0x180200200 slide-jump: cancels the recorded slide boost within 0.4s only when not fully ducked
	/// (m_duckState != 2); restores speeds inside (0.85 * slideMaxJumpSpeed, slideMaxJumpSpeed) to slideMaxJumpSpeed.
	/// </summary>
	internal static Vector3 ComputeSlideJumpVelocity( Vector3 velocity, bool hasActiveBoost, float boostDelta,
		float elapsedSinceSlideStart, in PilotSettings settings, bool fullyDucked = false,
		bool isSkipping = false, Vector3 groundNormal = default )
	{
		var next = velocity;
		var flat = next.WithZ( 0 );
		var speedSq = flat.LengthSquared;
		if ( hasActiveBoost && speedSq > 0.0001f )
		{
			var preSpeed = MathF.Sqrt( speedSq );
			var currentSpeed = preSpeed;
			if ( !fullyDucked && elapsedSinceSlideStart < SlideEarlyJumpCancelWindow && boostDelta > 0f )
			{
				var cancelled = MathF.Max( preSpeed - boostDelta, 0f );
				var scale = cancelled / preSpeed;
				next *= scale;
				currentSpeed = cancelled;
			}

			var jumpMax = MathF.Max( settings.SlideJumpMaxSpeed, 0f );
			var minFloor = jumpMax * SlideJumpFloorSpeedFraction;
			if ( jumpMax > 0f && speedSq > minFloor * minFloor && speedSq < jumpMax * jumpMax && currentSpeed > 0.0001f )
				next *= jumpMax / currentSpeed;
		}

		return ComputeGroundJumpVelocity( next, groundNormal, settings.SlideJumpHeight, isSkipping, settings );
	}

	/// <summary>
	/// Retail 0x18020CC30 ground-plane projection: maps horizontal movement velocity onto groundNormal
	/// while preserving 3D speed magnitude so slopes do not inflate travel distance.
	/// </summary>
	internal static Vector3 ProjectVelocityToGroundPlane( Vector3 velocity, Vector3 groundNormal )
	{
		var flat = velocity.WithZ( 0 );
		var speedSq = flat.LengthSquared;
		if ( speedSq < 0.0001f || groundNormal.LengthSquared < 0.5f ) return flat;
		var n = groundNormal.Normal;
		if ( n.z <= 0.001f || n.z >= 0.9999f ) return flat;

		var projected = new Vector3( flat.x * n.z, flat.y * n.z, -(flat.x * n.x + flat.y * n.y) );
		var projSq = projected.LengthSquared;
		if ( projSq < 0.0001f ) return flat;
		return projected * MathF.Sqrt( speedSq / projSq );
	}

	/// <summary>
	/// Lossless inverse of <see cref="ProjectVelocityToGroundPlane"/>: recovers the horizontal
	/// movement-plane velocity whose slope projection equals the body's in-plane velocity.
	/// </summary>
	internal static Vector3 UnprojectVelocityFromGroundPlane( Vector3 velocity, Vector3 groundNormal )
	{
		var flat = velocity.WithZ( 0 );
		var flatSq = flat.LengthSquared;
		if ( flatSq < 0.0001f || groundNormal.LengthSquared < 0.5f ) return flat;
		var n = groundNormal.Normal;
		if ( n.z <= 0.001f || n.z >= 0.9999f ) return flat;

		var inPlane = velocity - n * Vector3.Dot( velocity, n );
		var inPlaneSq = inPlane.LengthSquared;
		if ( inPlaneSq < 0.0001f ) return Vector3.Zero;
		return flat * MathF.Sqrt( inPlaneSq / flatSq );
	}

	// Measured in retail pov_pete_core.mdl at 30 fps. Level's root rises 58.1112u;
	// both wrists settle around frame 13 of Below, near the Level/Idle height family.
	internal const float MantleHangReach = 58.1112f;
	internal const float MantleGrabDuration = 13f / 30f;
	internal const float MantleGrabEnd = 13f / 40f;
	internal const float MantleHangLoopDuration = 113f / 30f;
	internal static bool RequiresMantleHang( float climbHeight ) => climbHeight >= 45f;

	internal static float ComputeMantleDuration( float climbHeight ) => RequiresMantleHang( climbHeight ) ? 32f / 30f
		: climbHeight < 16f ? 18f / 30f : 26f / 30f;

	internal const float MantlePullForwardThreshold = 0.45f;

	internal static bool AcceptMantlePull( float forward ) => forward >= MantlePullForwardThreshold;

	internal static Vector3 SampleMantlePath( Vector3 start, Vector3 hang, Vector3 end, float progress, float grabEnd )
	{
		if ( grabEnd <= 0f ) return EvaluateMantlePosition( start, end, progress );
		if ( grabEnd >= 1f )
		{
			var clamped = Math.Clamp( progress, 0f, 1f );
			return Vector3.Lerp( start, hang, clamped * clamped * (3f - 2f * clamped), true );
		}
		if ( progress >= grabEnd ) return EvaluateMantlePosition( hang, end, (progress - grabEnd) / (1f - grabEnd) );
		var t = Math.Clamp( progress / grabEnd, 0f, 1f );
		// Host capsule adapter, not an application of model root translation.
		return Vector3.Lerp( start, hang, t * t * (3f - 2f * t), true );
	}

	internal const float MantleMaxViewYawDegrees = 90f;

	/// <summary>Keeps camera yaw within ±maxHalfAngle of facing into the wall (-wallNormal) without auto-recentering.</summary>
	internal static float ClampMantleViewYaw( float eyeYaw, Vector3 wallNormal, float maxHalfAngle = MantleMaxViewYawDegrees )
	{
		var intoWall = -wallNormal.WithZ( 0 );
		if ( !float.IsFinite( eyeYaw ) || intoWall.LengthSquared < 0.01f ) return eyeYaw;
		var wallYaw = Rotation.LookAt( intoWall.Normal ).Yaw();
		var delta = Angles.NormalizeAngle( eyeYaw - wallYaw );
		if ( MathF.Abs( delta ) <= maxHalfAngle ) return eyeYaw;
		return Angles.NormalizeAngle( wallYaw + Math.Clamp( delta, -maxHalfAngle, maxHalfAngle ) );
	}

	internal static bool WantsEquippedSprint( Vector3 localInput, bool ducked, bool busy ) => !ducked && !busy && localInput.x > 0.5f;

	internal static Vector3 EvaluateMantlePosition( Vector3 startPos, Vector3 endPos, float progress )
	{
		var t = Math.Clamp( progress, 0f, 1f );
		// Phase 1 (0..0.55): rise cleanly above the ledge lip before pushing into the platform.
		var tz = Math.Clamp( t / 0.55f, 0f, 1f );
		var ez = 1f - MathF.Pow( 1f - tz, 3f );
		// Phase 2 (0.45..1.0): pull smoothly forward onto the cleared platform.
		var tx = Math.Clamp( (t - 0.45f) / 0.55f, 0f, 1f );
		var ex = tx * tx * (3f - 2f * tx);
		return new Vector3(
			float.Lerp( startPos.x, endPos.x, ex ),
			float.Lerp( startPos.y, endPos.y, ex ),
			float.Lerp( startPos.z, endPos.z, ez )
		);
	}

	/// <summary>
	/// Simplified wallrun camera roll inspired by 0x1802c1970, not the complete native filtering pipeline:
	/// tilts away from the wall up to wallrun_maxViewTilt (15 deg), projected against camera facing
	/// so looking toward/away from the wall stays natural, and attenuated by ADS blend.
	/// </summary>
	internal static float ComputeWallrunCameraRoll( Vector3 cameraRight, Vector3 wallNormal, float adsBlend, in PilotSettings settings )
	{
		var rightFlat = cameraRight.WithZ( 0 );
		var normalFlat = wallNormal.WithZ( 0 );
		if ( rightFlat.LengthSquared < 0.0001f || normalFlat.LengthSquared < 0.0001f ) return 0f;

		// In s&box, positive roll tilts the right edge down (clockwise around +X).
		// Wall on RIGHT -> wallNormal points LEFT -> Dot(right, wallNormal) < 0 -> negative roll (head leans left, away from wall).
		// Wall on LEFT  -> wallNormal points RIGHT -> Dot(right, wallNormal) > 0 -> positive roll (head leans right, away from wall).
		var projection = Vector3.Dot( rightFlat.Normal, normalFlat.Normal );
		var adsScale = 1f - Math.Clamp( adsBlend, 0f, 1f ) * 0.85f;
		return projection * settings.WallrunMaxViewTilt * adsScale;
	}

	/// <summary>
	/// Retail 0x1802C1970 slide camera roll: tilts up to slide_viewTiltSide (15 deg) when looking across
	/// the slide direction, scaled by speed / slide_viewTiltPlayerSpeed (400), with zero roll straight ahead.
	/// </summary>
	internal static float ComputeSlideCameraRoll( Vector3 cameraRight, Vector3 slideDir, float speed, float adsBlend, in PilotSettings settings )
	{
		var rightFlat = cameraRight.WithZ( 0 );
		var slideFlat = slideDir.WithZ( 0 );
		if ( rightFlat.LengthSquared < 0.0001f || slideFlat.LengthSquared < 0.0001f ) return 0f;

		var speedFactor = settings.SlideViewTiltPlayerSpeed > 1f
			? Math.Clamp( speed / settings.SlideViewTiltPlayerSpeed, 0f, 1f )
			: 1f;
		var adsScale = 1f - Math.Clamp( adsBlend, 0f, 1f ) * 0.85f;
		var sideDot = Vector3.Dot( rightFlat.Normal, slideFlat.Normal );
		return -sideDot * settings.SlideViewTiltSide * speedFactor * adsScale;
	}

	/// <summary>
	/// Presentation-only first-person eye height correction aligning host standing eye height to retail StandViewHeight (60u).
	/// Fades out linearly as the player crouches so crouch/slide eye height remains governed by the duck transition.
	/// </summary>
	internal static float ComputeStandEyeHeightOffset( float hostStandEyeHeight, float crouchFraction, in PilotSettings settings )
	{
		if ( !float.IsFinite( hostStandEyeHeight ) || hostStandEyeHeight <= 0f ) return 0f;
		var delta = Math.Clamp( settings.StandViewHeight - hostStandEyeHeight, -12f, 6f );
		return delta * (1f - Math.Clamp( crouchFraction, 0f, 1f ));
	}

	/// <summary>
	/// Retail pilot_base.set sprintViewOffset (-6u): lowers eye height from 60u to 54u while sprinting,
	/// suppressed smoothly during ADS so aiming sightlines stay level.
	/// </summary>
	internal static float ComputeSprintViewOffset( float sprintBlend, float adsBlend, in PilotSettings settings )
	{
		var blend = Math.Clamp( sprintBlend, 0f, 1f );
		var adsScale = 1f - Math.Clamp( adsBlend, 0f, 1f );
		return settings.SprintViewOffset * blend * adsScale;
	}

	/// <summary>
	/// Retail pilot_base.set sprinttiltMaxRoll (2 deg): subtle camera roll while sprinting into lateral strafe or turns.
	/// Positive rawSideInput is left in s&box; strafing left or turning left tilts slightly into the turn.
	/// </summary>
	internal static float ComputeSprintCameraRoll( float rawSideInput, float yawRateDegPerSec, float sprintBlend, float adsBlend, in PilotSettings settings )
	{
		var blend = Math.Clamp( sprintBlend, 0f, 1f );
		if ( blend <= 0.001f || settings.SprintTiltMaxRoll <= 0f ) return 0f;
		var adsScale = 1f - Math.Clamp( adsBlend, 0f, 1f ) * 0.9f;
		var strafeFactor = Math.Clamp( -rawSideInput, -1f, 1f ) * 0.65f;
		var turnFactor = Math.Clamp( -yawRateDegPerSec / 180f, -1f, 1f ) * 0.65f;
		var combined = Math.Clamp( strafeFactor + turnFactor, -1f, 1f );
		return combined * settings.SprintTiltMaxRoll * blend * adsScale;
	}

	/// <summary>Retail pilot_mp.set dynamic FOV multiplier: applies slideFOVScale (1.1) while sliding only, suppressed in ADS.</summary>
	internal static float ComputeTargetFovScale( bool isSliding, bool isWallrunning, float horizontalSpeed, float adsBlend, in PilotSettings settings )
	{
		var adsScale = 1f - Math.Clamp( adsBlend, 0f, 1f );
		var target = isSliding ? settings.SlideFovScale : 1f;
		return float.Lerp( 1f, target, adsScale );
	}

	// Retail client.dll registration at 0x180864030/0x180864070 and checks at 0x180204C2C/0x180204CBC.
	internal const float FreefallSoundHeight = 200f;
	internal const float FreefallSoundAutoplay = 1f;
	internal static bool ShouldPlayFreefallSound( bool usedJet, bool alreadyPlayed, float downwardSeconds, bool clearToHeight ) =>
		!usedJet && !alreadyPlayed && downwardSeconds > 0f && (clearToHeight || downwardSeconds > FreefallSoundAutoplay);

	/// <summary>Cushions high-speed downward velocity just before touchdown so Jump Kit pilots take no fall damage.</summary>
	internal static float CushionFallSpeed( float verticalVelocity ) =>
		verticalVelocity < -FallCushionTriggerSpeed ? -FallCushionMaxLandingSpeed : verticalVelocity;

	internal static Vector3 ClampHorizontal( Vector3 velocity, float maxSpeed )
	{
		var flat = velocity.WithZ( 0 );
		var lenSq = flat.LengthSquared;
		if ( lenSq <= maxSpeed * maxSpeed || lenSq < 0.0001f ) return velocity;
		return (flat * (maxSpeed / MathF.Sqrt( lenSq ))).WithZ( velocity.z );
	}

	/// <summary>
	/// Drives s&amp;box's native Citizen/Human AnimGraph special_movement_states (LedgeGrab=1, Slide=3)
	/// and 3P body lean without replacing the player's model or attaching a backpack.
	/// </summary>
	internal static PilotThirdPersonBodyPose ComputeThirdPersonBodyPose(
		bool isMantling,
		float mantleProgress,
		bool isWallrunning,
		float wallSide,
		Vector3 wallNormal,
		bool isSliding,
		float slideBlend,
		Vector3 slideDirection )
	{
		const int SpecialNone = 0;
		const int SpecialLedgeGrab = 1;
		const int SpecialSlide = 3;

		var wallFacing = wallNormal.WithZ( 0 ).LengthSquared > 0.01f ? (Vector3?)(-wallNormal.WithZ( 0 ).Normal) : null;

		if ( isMantling )
		{
			var arc = MathF.Sin( Math.Clamp( mantleProgress, 0f, 1f ) * MathF.PI );
			return new( SpecialLedgeGrab, Climbing: true, PitchDegrees: 18f * arc, RollDegrees: 0f, FacingDirection: wallFacing );
		}

		if ( isWallrunning )
		{
			var side = Math.Clamp( wallSide, -1f, 1f );
			return new( SpecialNone, Climbing: false, PitchDegrees: 6f, RollDegrees: -side * 26f, FacingDirection: null );
		}

		var clampedSlide = Math.Clamp( slideBlend, 0f, 1f );
		if ( isSliding || clampedSlide > 0.01f )
		{
			var slideFacing = isSliding && slideDirection.WithZ( 0 ).LengthSquared > 0.01f
				? (Vector3?)slideDirection.WithZ( 0 ).Normal
				: null;
			return new( isSliding || clampedSlide > 0.35f ? SpecialSlide : SpecialNone, Climbing: false,
				PitchDegrees: -18f * clampedSlide, RollDegrees: 0f, FacingDirection: slideFacing );
		}

		return default;
	}
}

internal readonly record struct PilotThirdPersonBodyPose(
	int SpecialMoveState,
	bool Climbing,
	float PitchDegrees,
	float RollDegrees,
	Vector3? FacingDirection );

/// <summary>
/// Critically damped vertical landing spring (settles within ~0.25s) used to dip the first-person camera
/// and viewmodel on touchdown. Impulse strength ramps from 180 u/s (none) to 600 u/s (full).
/// </summary>
internal struct PilotLandingSpring
{
	internal const float TriggerSpeed = 180f;
	internal const float StrengthSpan = 420f;
	internal const float MinStrength = 0.05f;
	internal const float BaseImpulse = 18f;
	internal const float StrengthImpulse = 32f;
	internal const float Stiffness = 170f;
	internal const float Damping = 24f;
	internal const float MinOffset = -5.5f;
	internal const float MaxOffset = 1.5f;
	internal const float RestOffset = 0.01f;
	internal const float RestVelocity = 0.05f;

	float _offset;
	float _velocity;

	internal float Offset => _offset;

	internal void Reset() => this = default;

	/// <summary>Applies a downward impulse for a landing at <paramref name="impactSpeed"/>; returns the 0..1 strength (0 when too soft).</summary>
	internal float Trigger( float impactSpeed )
	{
		var strength = Math.Clamp( (impactSpeed - TriggerSpeed) / StrengthSpan, 0f, 1f );
		if ( strength <= MinStrength ) return 0f;
		_velocity -= BaseImpulse + strength * StrengthImpulse;
		return strength;
	}

	internal float Step( float dt )
	{
		var step = MathF.Max( dt, 0f );
		if ( step <= 0f ) return _offset;
		var accel = -Stiffness * _offset - Damping * _velocity;
		_velocity += accel * step;
		_offset = Math.Clamp( _offset + _velocity * step, MinOffset, MaxOffset );
		if ( MathF.Abs( _offset ) < RestOffset && MathF.Abs( _velocity ) < RestVelocity )
		{
			_offset = 0f;
			_velocity = 0f;
		}
		return _offset;
	}
}

/// <summary>
/// Retail client.dll 0x1801F5500 m_duckState machine (0=Standing, 1=Ducking, 2=Ducked, 3=Unducking).
/// Normal duck takes 400ms, slide duck takes 200ms, unduck takes 200ms.
/// </summary>
internal struct PilotDuckState
{
	internal const int Standing = 0;
	internal const int Ducking = 1;
	internal const int Ducked = 2;
	internal const int Unducking = 3;

	internal const float NormalDuckDuration = 0.4f;
	internal const float SlideDuckDuration = 0.2f;
	internal const float UnduckDuration = 0.2f;

	float _duration;
	float _remaining;

	internal int State { get; private set; }
	internal bool IsFullyDucked => State == Ducked;

	internal void Reset( bool alreadyDucked = false )
	{
		State = alreadyDucked ? Ducked : Standing;
		_duration = 0f;
		_remaining = 0f;
	}

	internal void OnSlideStarted()
	{
		if ( State == Ducked ) return;
		if ( State == Ducking )
		{
			_duration = SlideDuckDuration;
			_remaining = MathF.Min( _remaining, SlideDuckDuration );
			return;
		}
		var progress = State == Unducking
			? Math.Clamp( (UnduckDuration - _remaining) / UnduckDuration, 0f, 1f )
			: 1f;
		State = Ducking;
		_duration = SlideDuckDuration;
		_remaining = progress * SlideDuckDuration;
	}

	internal void Step( bool wantsDuck, bool isSliding, float dt )
	{
		var step = MathF.Max( dt, 0f );
		if ( wantsDuck )
		{
			if ( State == Standing )
			{
				State = Ducking;
				_duration = isSliding ? SlideDuckDuration : NormalDuckDuration;
				_remaining = _duration;
			}
			else if ( State == Unducking )
			{
				var progress = Math.Clamp( (UnduckDuration - _remaining) / UnduckDuration, 0f, 1f );
				State = Ducking;
				_duration = isSliding ? SlideDuckDuration : NormalDuckDuration;
				_remaining = progress * _duration;
			}

			if ( State == Ducking )
			{
				_remaining = MathF.Max( 0f, _remaining - step );
				if ( _remaining <= 0f )
					State = Ducked;
			}
			return;
		}

		if ( State == Ducked )
		{
			State = Unducking;
			_duration = UnduckDuration;
			_remaining = UnduckDuration;
		}
		else if ( State == Ducking )
		{
			var duckedFraction = _duration > 0.001f ? Math.Clamp( 1f - _remaining / _duration, 0f, 1f ) : 1f;
			State = Unducking;
			_duration = UnduckDuration;
			_remaining = duckedFraction * UnduckDuration;
		}

		if ( State == Unducking )
		{
			_remaining = MathF.Max( 0f, _remaining - step );
			if ( _remaining <= 0f )
				State = Standing;
		}
	}
}

/// <summary>View-only duck fraction; follows the committed player stance and never changes the hull.</summary>
internal struct PilotDuckViewState
{
	internal const float DuckSeconds = 0.4f;
	internal const float UnduckSeconds = 0.2f;
	internal const float FastDuckSeconds = 0.2f;
	double _transitionStartedAt, _lastSampledAt;
	float _from, _to, _duration;
	bool _initialized;
	internal float Fraction { get; private set; }

	internal void Reset() => this = default;

	internal float Sample( double now, bool crouching, bool fastDown = false )
	{
		if ( !double.IsFinite( now ) ) return Fraction;
		var target = crouching ? 1f : 0f;
		if ( !_initialized || now < _lastSampledAt )
		{
			_initialized = true;
			_from = _to = Fraction = target;
			_lastSampledAt = _transitionStartedAt = now;
			return Fraction;
		}
		if ( now == _lastSampledAt ) return Fraction;
		_lastSampledAt = now;
		var t = _duration > 0 ? Math.Clamp( (float)(now - _transitionStartedAt) / _duration, 0f, 1f ) : 1f;
		Fraction = float.Lerp( _from, _to, t * t * (3f - 2f * t) );
		if ( target != _to )
		{
			_from = Fraction;
			_to = target;
			_duration = (_to > _from ? (fastDown ? FastDuckSeconds : DuckSeconds) : UnduckSeconds) * MathF.Abs( _to - _from );
			_transitionStartedAt = now;
		}
		return Fraction;
	}

	// Retail client.dll 0x1800D21A9: translate along view up, with ADS suppressing the offset.
	internal static float Offset( float authoredOffset, float duckFraction, float adsFraction ) =>
		authoredOffset * MathF.Sin( Math.Clamp( duckFraction, 0f, 1f ) * (MathF.PI * 0.5f) ) * (1f - Math.Clamp( adsFraction, 0f, 1f ));
}

/// <summary>Retail client 0x1801F1BD0 keyboard jump grace. This is a discrete direction press, not mouse steering.</summary>
internal static class PilotJumpSteeringRules
{
	internal const float FullStrengthUntil = .2f;
	internal const float ExpiresAfter = .5f;
	internal const float Strength = .7f;
	internal const float MaxSprintFraction = .7f;
	internal const int Forward = 8, Backward = 16, Left = 512, Right = 1024;
	internal const int DirectionMask = Forward | Backward | Left | Right;

	internal static int PressedDirections( int current, int previous ) => current & ~previous & DirectionMask;
	internal static Vector3 DigitalWish( int buttons, Rotation eyes )
	{
		var ahead = ((buttons & Forward) != 0 ? 1f : 0f) - ((buttons & Backward) != 0 ? 1f : 0f);
		var left = ((buttons & Left) != 0 ? 1f : 0f) - ((buttons & Right) != 0 ? 1f : 0f);
		var flatEyes = Rotation.FromYaw( eyes.Yaw() );
		return (flatEyes.Forward * ahead + flatEyes.Left * left).Normal;
	}
	internal static float Alpha( float sinceJump ) => sinceJump < 0f || sinceJump >= ExpiresAfter ? 0f
		: Strength * Math.Clamp( (ExpiresAfter - sinceJump) / (ExpiresAfter - FullStrengthUntil), 0f, 1f );

	internal static Vector3 Redirect( Vector3 velocity, Vector3 digitalWish, float sinceJump, float sprintSpeed, bool newlyPressed )
	{
		var alpha = Alpha( sinceJump );
		if ( !newlyPressed || alpha <= 0f || digitalWish.WithZ( 0 ).LengthSquared < .0001f ) return velocity;
		var flat = velocity.WithZ( 0 );
		var speed = flat.Length;
		if ( speed <= .0001f ) return velocity;
		var blended = flat / speed + (digitalWish.WithZ( 0 ).Normal - flat / speed) * alpha;
		// Native intentionally avoids renormalization at the near-opposite cancellation singularity.
		var candidate = blended.Length > .01f ? blended.Normal * speed : blended;
		var change = candidate - flat;
		var limit = MathF.Max( 0f, sprintSpeed ) * MaxSprintFraction;
		if ( change.Length > limit ) change = change.Normal * limit;
		return (flat + change).WithZ( velocity.z );
	}
}

/// <summary>
/// Pure trajectory-adjustment rules for retail window_hint_* assistance (0x1801fc150).
/// Computes a bounded velocity nudge toward a detected window opening without teleporting origin.
/// </summary>
internal static class PilotWindowHintRules
{
	// Retail client.dll convar defaults (0x1808667f0..0x1808668f0).
	internal const float LookaheadTime = 0.8f;
	internal const float MaxHorzVelChangeDot = 0.966f;
	internal const float MaxVelChangeUp = 80f;
	internal const float MaxVelChangeDown = 150f;
	internal const float MinHorzVel = 100f;
	internal const float MinDistance = 20f;
	internal const float MaxProbeDistance = 260f;

	/// <summary>
	/// Computes a bounded ballistic velocity adjustment that guides a jumping pilot through
	/// <paramref name="openingCenter"/> within retail lookahead and delta-v limits.
	/// </summary>
	internal static bool TryComputeAdjustedVelocity( Vector3 origin, Vector3 velocity, Vector3 openingCenter,
		Vector3 eyeForward, float gravity, out Vector3 adjusted )
	{
		adjusted = velocity;
		if ( !origin.IsFinite || !velocity.IsFinite || !openingCenter.IsFinite || gravity <= 0f )
			return false;

		var deltaXY = (openingCenter - origin).WithZ( 0f );
		var distXY = deltaXY.Length;
		if ( distXY < MinDistance || distXY > MaxProbeDistance )
			return false;

		var targetDir = deltaXY / distXY;
		var flatVel = velocity.WithZ( 0f );
		var horzSpeed = flatVel.Length;

		// Require either existing velocity or look direction to align within the retail ~15° cone.
		var refDir = horzSpeed >= MinHorzVel
			? flatVel / horzSpeed
			: eyeForward.WithZ( 0f ).LengthSquared > 0.0001f ? eyeForward.WithZ( 0f ).Normal : Vector3.Zero;
		if ( refDir.LengthSquared < 0.5f || Vector3.Dot( refDir, targetDir ) < MaxHorzVelChangeDot )
			return false;

		var targetHorzSpeed = MathF.Max( horzSpeed, MinHorzVel );
		var timeToOpening = distXY / targetHorzSpeed;
		if ( timeToOpening < 0.04f || timeToOpening > LookaheadTime )
			return false;

		var deltaZ = openingCenter.z - origin.z;
		var requiredZ = (deltaZ + 0.5f * gravity * timeToOpening * timeToOpening) / timeToOpening;
		var deltaVz = requiredZ - velocity.z;
		if ( deltaVz > MaxVelChangeUp || deltaVz < -MaxVelChangeDown )
			return false;

		adjusted = targetDir * targetHorzSpeed + Vector3.Up * requiredZ;
		return true;
	}
}

/// <summary>
/// Pure Source/Quake TryPlayerMove geometric clip-plane math for static convex-hull sweep-and-slide.
/// Keeps static wall/slope/corner sliding bounce-free and unit-testable without a Scene.
/// </summary>
internal static class PilotStaticMoveRules
{
	internal const int MaxBumps = 4;
	internal const int MaxClipPlanes = 5;
	internal const float SurfaceStandoff = 0.03125f;
	internal const float SolidNudgeDistance = 0.0625f;
	internal const float GroundClearance = 1f;
	internal const float DuplicatePlaneDot = 0.999f;

	/// <summary>
	/// Projects velocity onto the plane defined by <paramref name="normal"/>, removing any inward component
	/// without adding bounce or altering tangential speed.
	/// </summary>
	internal static Vector3 ClipVelocity( Vector3 velocity, Vector3 normal )
	{
		if ( normal.LengthSquared < 0.0001f ) return velocity;
		var n = normal.Normal;
		var backoff = Vector3.Dot( velocity, n );
		if ( backoff < 0f )
			velocity -= n * backoff;
		var residual = Vector3.Dot( velocity, n );
		if ( residual < 0f )
			velocity -= n * residual;
		return velocity;
	}

	/// <summary>
	/// Projects overhanging ceiling normals horizontally while grounded so moving beneath an angled
	/// overhang slides laterally instead of jamming downward into the floor.
	/// </summary>
	internal static Vector3 NormalizeImpactNormal( Vector3 hitNormal, Vector3 groundNormal, bool grounded )
	{
		if ( hitNormal.LengthSquared < 0.0001f ) return Vector3.Up;
		var n = hitNormal.Normal;
		if ( !grounded || n.z >= -0.001f || groundNormal.LengthSquared < 0.5f ) return n;
		var g = groundNormal.Normal;
		var projected = n - g * Vector3.Dot( n, g );
		return projected.LengthSquared > 0.0001f ? projected.Normal : n;
	}

	/// <summary>
	/// Solves sliding velocity against accumulated static collision planes (up to 2-plane crease slide,
	/// zeroing in 3-plane corners or when clipped velocity would reverse against <paramref name="primalVelocity"/>).
	/// </summary>
	internal static Vector3 SolveSlideVelocity( Vector3 primalVelocity, Vector3 currentVelocity, ReadOnlySpan<Vector3> planes )
	{
		if ( planes.Length == 0 ) return currentVelocity;

		if ( planes.Length == 1 )
		{
			var single = ClipVelocity( currentVelocity, planes[0] );
			return Vector3.Dot( single, primalVelocity ) <= 0f ? Vector3.Zero : single;
		}

		for ( var i = 0; i < planes.Length; i++ )
		{
			var candidate = ClipVelocity( currentVelocity, planes[i] );
			var valid = true;
			for ( var j = 0; j < planes.Length; j++ )
			{
				if ( i != j && Vector3.Dot( candidate, planes[j] ) < -0.001f )
				{
					valid = false;
					break;
				}
			}

			if ( valid )
				return Vector3.Dot( candidate, primalVelocity ) <= 0f ? Vector3.Zero : candidate;
		}

		if ( planes.Length == 2 )
		{
			var crease = Vector3.Cross( planes[0], planes[1] );
			if ( crease.LengthSquared > 0.0001f )
			{
				var dir = crease.Normal;
				var alongCrease = dir * Vector3.Dot( currentVelocity, dir );
				return Vector3.Dot( alongCrease, primalVelocity ) <= 0f ? Vector3.Zero : alongCrease;
			}
		}

		return Vector3.Zero;
	}
}

internal static class PilotZiplineRules
{
	internal const float HandHeight = 64f;
	internal const float UseDistance = 96f;
	internal static bool IsValidSegment( Vector3 start, Vector3 end ) =>
		float.IsFinite( start.x ) && float.IsFinite( start.y ) && float.IsFinite( start.z )
		&& float.IsFinite( end.x ) && float.IsFinite( end.y ) && float.IsFinite( end.z )
		&& (end - start).Length >= 32f && (end - start).Length <= 32768f;

	internal static float ClosestFraction( Vector3 point, Vector3 start, Vector3 end )
	{
		var line = end - start;
		return line.LengthSquared <= 0.001f ? 0f : Math.Clamp( Vector3.Dot( point - start, line ) / line.LengthSquared, 0f, 1f );
	}

	internal static int ChooseDirection( Vector3 start, Vector3 end, Vector3 forward, float fraction ) =>
		fraction < 0.02f ? 1 : fraction > 0.98f ? -1 : Vector3.Dot( end - start, forward ) >= 0f ? 1 : -1;

	internal static float Advance( float fraction, int direction, float speed, float length, float dt ) =>
		Math.Clamp( fraction + Math.Sign( direction ) * MathF.Max( 0f, speed ) * MathF.Max( 0f, dt ) / MathF.Max( 1f, length ), 0f, 1f );

	internal static Vector3 RiderPosition( Vector3 start, Vector3 end, float fraction ) =>
		start + (end - start) * Math.Clamp( fraction, 0f, 1f ) - Vector3.Up * HandHeight;

	internal static bool CanReach( Vector3 eye, Vector3 start, Vector3 end ) =>
		IsValidSegment( start, end ) && eye.Distance( start + (end - start) * ClosestFraction( eye, start, end ) ) <= UseDistance;
}
