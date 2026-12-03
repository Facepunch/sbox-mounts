using System;
using System.Text.RegularExpressions;
using GoldSrc.Bsp;
using GoldSrc.DayOfDefeat;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private void RegisterDoDTeamSpawn( Entity entity, SpawnPoint spawn )
	{
		switch ( entity.ClassName )
		{
			case "info_player_allies" or "info_initial_player_allies":
				_mapState.GameObject.GetOrAddComponent<TeamSpawns>().Allies.Add( spawn );
				break;
			case "info_player_axis" or "info_initial_player_axis":
				_mapState.GameObject.GetOrAddComponent<TeamSpawns>().Axis.Add( spawn );
				break;
		}
	}

	private bool SpawnDoDObjective( Entity entity )
	{
		if ( entity.ClassName == "dod_score_ent" )
		{
			SpawnDoDScoreEvent( entity );
			return true;
		}
		if ( entity.ClassName == "dod_round_timer" )
		{
			var timerObject = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin, NetworkMode = NetworkMode.Object };
			var timer = timerObject.AddComponent<RoundTimer>();
			timer.TargetName = entity.TargetName;
			timer.Duration = ReadWholeSeconds( entity, "round_timer_length" );
			timer.ShowClock = (entity.SpawnFlags & 1) != 0;
			timer.StartOnRoundStart = (entity.SpawnFlags & 2) == 0;
			RegisterTarget( entity, timer );
			WireTrigger( entity, timer, delayed: false );
			return true;
		}
		if ( entity.ClassName == "dod_object" )
		{
			SpawnDoDObjectiveItem( entity );
			return true;
		}
		if ( entity.ClassName == "env_state" )
		{
			SpawnDoDLocalState( entity );
			return true;
		}
		if ( entity.ClassName is not ("dod_control_point" or "dod_control_point_master" or "dod_point_relay") ) return false;
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin, WorldRotation = entity.Rotation };
		switch ( entity.ClassName )
		{
			case "dod_control_point":
				go.NetworkMode = NetworkMode.Object;
				var point = go.AddComponent<ControlPoint>();
				point.Score = GetDoDTeamScore();
				point.TargetName = entity.TargetName;
				point.Group = entity.GetString( "point_group", "" );
				point.TeamPoints = entity.GetInt( "point_team_points" );
				// Despite their names, positive values disable a team's direct touch capture.
				point.AllowAlliesTouch = entity.GetInt( "point_can_allies_touch" ) <= 0;
				point.AllowAxisTouch = entity.GetInt( "point_can_axis_touch" ) <= 0;
				point.Neutral = ReadPointState( entity, "reset" );
				point.Allies = ReadPointState( entity, "allies" );
				point.Axis = ReadPointState( entity, "axis" );
				point.Renderer = go.AddComponent<SkinnedModelRenderer>();
				point.Renderer.UseAnimGraph = false;
				point.Owner = ReadObjectiveTeam( entity, "point_default_owner" );
				RegisterTarget( entity, point, null, null, null, nameof( MapEntity.Kill ) );
				_wiring.Add( () =>
				{
					point.Neutral.Output = BuildFire( entity.GetString( "point_reset_target" ) );
					point.Allies.Output = BuildFire( entity.GetString( "point_allies_target" ) );
					point.Axis.Output = BuildFire( entity.GetString( "point_axis_target" ) );
				} );
				break;

			case "dod_control_point_master":
				go.NetworkMode = NetworkMode.Object;
				var master = go.AddComponent<ControlPointMaster>();
				master.TargetName = entity.TargetName;
				master.Group = entity.GetString( "cpm_group", "" );
				RegisterTarget( entity, master, null, null, null, nameof( MapEntity.Kill ) );
				_wiring.Add( () =>
				{
					master.OnAlliesCapture = BuildFire( entity.GetString( "allies_capture_target" ) );
					master.OnAxisCapture = BuildFire( entity.GetString( "axis_capture_target" ) );
				} );
				break;

			case "dod_point_relay":
				var relay = go.AddComponent<PointRelay>();
				relay.TargetName = entity.TargetName;
				relay.Team = ReadObjectiveTeam( entity, "dod_relay_team" );
				RegisterTarget( entity, relay );
				_wiring.Add( () => relay.Point = _mapState.Find( entity.Target ) as ControlPoint );
				break;
		}
		return true;
	}

	private TeamScore _dodTeamScore;

	private TeamScore GetDoDTeamScore()
	{
		if ( _dodTeamScore.IsValid() ) return _dodTeamScore;
		var score = new GameObject( true, "Day of Defeat team score" ) { NetworkMode = NetworkMode.Object };
		return _dodTeamScore = score.AddComponent<TeamScore>();
	}

	private void SpawnDoDScoreEvent( Entity entity )
	{
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin };
		var score = go.AddComponent<ScoreEvent>();
		score.Score = GetDoDTeamScore();
		score.TargetName = entity.TargetName;
		score.Team = (ObjectiveTeam)entity.GetInt( "team" );
		score.Points = entity.GetInt( "score_points" );
		score.ResetGroup = entity.GetString( "noise" );
		score.Message = ReadDoDScoreMessage( entity.GetString( "message" ) );
		score.ItemResetDelay = ReadWholeSeconds( entity, "score_resetitemtime" );
		score.RoundResetDelay = ReadWholeSeconds( entity, "score_resetplayerstime" );
		if ( score.RoundResetDelay > 0 ) _mapState.GameObject.GetOrAddComponent<RoundState>();
		RegisterTarget( entity, score );
	}

	// Retail parses these as integers, including fractional strings in stock maps.
	private static int ReadWholeSeconds( Entity entity, string key ) =>
		int.TryParse( entity.GetString( key )?.Split( '.', 2 )[0], out var seconds ) ? seconds : 0;

	Dictionary<string, string> _dodScoreText;

	private TitleMessage ReadDoDScoreMessage( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return default;
		var message = ResolveTitle( name );
		if ( message.Text is not { Length: > 1 } text || text[0] != '#' ) return message;

		if ( _dodScoreText is null )
		{
			_dodScoreText = new( StringComparer.OrdinalIgnoreCase );
			if ( Host.FindFile( "resource/dod_english.txt" ) is { } path )
			{
				const string pattern = """(?m)^\s*"([^"]+)"[ \t]+"((?:\\.|[^"\\])*)"\s*$""";
				foreach ( Match match in Regex.Matches( Host.FileSystem.ReadAllText( path ), pattern ) )
					_dodScoreText[match.Groups[1].Value] = match.Groups[2].Value.Replace( @"\n", "\n" ).Replace( "\\\"", "\"" );
			}
		}

		message.Text = _dodScoreText.GetValueOrDefault( text[1..], text[1..] );
		return message;
	}

	private ControlPoint.TeamState ReadPointState( Entity entity, string team )
	{
		var model = entity.GetString( $"point_{team}_model" );
		var sound = entity.GetString( $"point_{team}_capsound" );
		return new()
		{
			Model = string.IsNullOrEmpty( model ) ? null : LoadMountedModel( model ),
			BodyGroup = entity.GetInt( $"point_{team}_model_bodygroup" ),
			CaptureSound = string.IsNullOrEmpty( sound ) ? null : BuildSoundEvent( sound )
		};
	}

	private static ObjectiveTeam ReadObjectiveTeam( Entity entity, string key ) =>
		(ObjectiveTeam)Math.Clamp( entity.GetInt( key ), 0, 2 );

	private void SpawnDoDLocalState( Entity entity )
	{
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin };
		var state = go.AddComponent<LocalState>();
		state.TargetName = entity.TargetName;
		state.State = (entity.SpawnFlags & 1) != 0 ? LocalState.Phase.On : LocalState.Phase.Off;
		state.TurnOnTime = MathF.Max( 0, entity.GetFloat( "turnontime" ) );
		state.TurnOffTime = MathF.Max( 0, entity.GetFloat( "turnofftime" ) );
		RegisterTarget( entity, state );
		_wiring.Add( () =>
		{
			var on = ReadStateOutput( entity.GetInt( "onmode" ) );
			var off = ReadStateOutput( entity.GetInt( "offmode" ) );
			if ( on is { } onUse )
			{
				state.TargetsWhenOn = BuildFire( state.Target, onUse );
				state.OnTurnedOn = BuildFire( entity.GetString( "noise1" ), onUse );
			}
			if ( off is { } offUse )
			{
				state.TargetsWhenOff = BuildFire( state.Target, offUse );
				state.OnTurnedOff = BuildFire( entity.GetString( "noise2" ), offUse );
			}
		} );
	}

	private static UseType? ReadStateOutput( int mode ) => mode switch
	{
		1 => UseType.On,
		2 => UseType.Off,
		3 => UseType.Kill,
		4 => null,
		_ => UseType.Toggle
	};

	private void AddDoDDemolitionTarget( BreakableBrush brush, Entity entity, BspModel model )
	{
		var group = entity.GetString( "capobj_group" );
		if ( string.IsNullOrEmpty( group ) ) return;

		var center = (model.Mins + model.Maxs) * 0.5f;
		brush.GameObject.NetworkMode = NetworkMode.Object;
		var demolition = brush.GameObject.AddComponent<DemolitionTarget>();
		demolition.Map = _mapState;
		demolition.Brush = brush;
		demolition.Bounds = new BBox( model.Mins - center, model.Maxs - center );
		demolition.RequiredGroup = group;
		demolition.HudSprite = ReadDoDSpriteName( entity, "capobj_hud_sprite" );
		if ( demolition.HudSprite is not null )
			_mapState.GameObject.GetOrAddComponent<ObjectiveHud>().DemolitionSites.Add( demolition );
		demolition.AlliesOnly = (entity.SpawnFlags & 16) != 0;
		demolition.AxisOnly = (entity.SpawnFlags & 32) != 0;
		var delay = entity.GetFloat( "tntdelay" );
		demolition.Fuse = delay >= 1 ? delay : 0.1f;
		_wiring.Add( () => demolition.OnPlanted = BuildFire( entity.GetString( "tnttrigger" ) ) );
	}

	private void SpawnDoDObjectiveItem( Entity entity )
	{
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin, WorldRotation = entity.Rotation };
		go.NetworkMode = NetworkMode.Object;
		var item = go.AddComponent<ObjectiveItem>();
		item.TargetName = entity.TargetName;
		item.Group = entity.GetString( "object_group" );
		item.DefendingTeam = ReadObjectiveTeam( entity, "object_owner" );
		item.CarrySpeed = MathF.Max( 0, entity.GetFloat( "object_carryspeed", 0.5f ) );
		item.ReturnTime = Math.Clamp( entity.GetInt( "object_resettime", 60 ), 0, 600 );
		item.ReturnOnTouch = entity.GetInt( "object_resetontouch", 1 ) != 0;
		item.Renderer = go.AddComponent<ModelRenderer>();
		item.Renderer.Model = LoadMountedModel( entity.GetString( "model", "models/mapmodels/hk_satchel.mdl" ) );
		item.PickupSound = BuildSoundEvent( entity.GetString( "object_takesound" ) );
		item.DropSound = BuildSoundEvent( entity.GetString( "object_dropsound" ) );
		item.ReturnSound = BuildSoundEvent( entity.GetString( "object_returnsound" ) );
		item.CaptureSound = BuildSoundEvent( entity.GetString( "object_capsound" ) );
		item.HudSprite = ReadDoDSpriteName( entity, "object_hud_sprite" );
		item.CarrierSprite = ReadDoDSpriteName( entity, "object_player_sprite" );
		if ( item.HudSprite is not null ) _mapState.GameObject.GetOrAddComponent<ObjectiveHud>();
		RegisterTarget( entity, item, null, null, null, nameof( MapEntity.Kill ) );
		WireTrigger( entity, item, delayed: false );
	}

	private void SpawnDoDCaptureArea( Entity entity, BspModel model )
	{
		var go = new GameObject( true, EntityName( entity ) ) { IsStatic = true, WorldPosition = entity.Origin };
		go.NetworkMode = NetworkMode.Object;
		var area = go.AddComponent<CaptureArea>();
		area.Bounds = new BBox( model.Mins, model.Maxs );
		area.CaptureTime = MathF.Max( 0, entity.GetFloat( "area_time_to_cap", 5 ) );
		area.RequiredObjectGroup = entity.GetString( "area_object_group" );
		area.HudSprite = ReadDoDSpriteName( entity, "area_hud_sprite" );
		if ( area.HudSprite is not null )
			_mapState.GameObject.GetOrAddComponent<ObjectiveHud>().CaptureAreas.Add( area );
		area.TargetName = entity.TargetName;
		RegisterTarget( entity, area, null, null, null, nameof( MapEntity.Kill ) );
		_wiring.Add( () =>
		{
			area.Point = _mapState.Find( area.Target ) as ControlPoint;
			area.Allies = ReadAreaRules( entity, "allies" );
			area.Axis = ReadAreaRules( entity, "axis" );
		} );
	}

	private static string ReadDoDSpriteName( Entity entity, string key )
	{
		var sprite = entity.GetString( key );
		return sprite is { Length: > 12 } && sprite.StartsWith( "sprites/", StringComparison.OrdinalIgnoreCase ) &&
			sprite.EndsWith( ".spr", StringComparison.OrdinalIgnoreCase ) ? sprite[8..^4] : null;
	}

	private CaptureArea.TeamRules ReadAreaRules( Entity entity, string team ) => new()
	{
		CanCapture = entity.GetInt( $"area_{team}_cancap", 1 ) != 0,
		PlayersRequired = Math.Max( 1, entity.GetInt( $"area_{team}_numcap", 1 ) ),
		OnStart = BuildFire( entity.GetString( $"area_{team}_startcap" ) ),
		OnBreak = BuildFire( entity.GetString( $"area_{team}_breakcap" ) ),
		OnComplete = BuildFire( entity.GetString( $"area_{team}_endcap" ) )
	};

	private void SpawnMachineGunNest( Entity entity, BspModel model )
	{
		// GoldSrc sets the trigger size to the BSP model bounds. Facing is independent of the brush.
		var center = (model.Mins + model.Maxs) * 0.5f;
		var go = new GameObject( true, EntityName( entity ) ) { IsStatic = true, WorldPosition = entity.Origin + center };
		var nest = go.AddComponent<MachineGunNest>();
		nest.Bounds = new BBox( model.Mins - center, model.Maxs - center );
		nest.FacingYaw = entity.Angles.yaw;
		nest.FacingRange = Math.Clamp( entity.GetInt( "sandbag_range", 5 ), 0, 180 );
		nest.TargetName = entity.TargetName;
		RegisterTarget( entity, nest, null, null, null, nameof( MapEntity.Kill ) );
	}
}
