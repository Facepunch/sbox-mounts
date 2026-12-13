namespace Quake;

partial class MapBuilder
{
	private FlagMatch flags;

	private void AddFlagGoal( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var goal = go.AddComponent<FlagGoal>();
		goal.Match = flags;
		goal.Team = entity.TypeName == "item_flag_team1" ? FlagMatch.Team.Red : FlagMatch.Team.Blue;
		goal.Sound = Host.AssetPath( PakDir, "sound/misc/flagcap.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/ctfbase.mdl", "vmdl" ) is { } path )
		{
			var stand = go.AddComponent<ModelRenderer>();
			stand.Model = Model.Load( path );
			stand.MaterialGroup = $"Skin {(int)goal.Team}";
		}
		var touch = go.AddComponent<BoxCollider>();
		touch.IsTrigger = true;
		touch.Center = Vector3.Up * 4;
		touch.Scale = new Vector3( 16, 16, 8 );
	}

	private void AddTeamStart( BSP.Entity entity, GameObject world )
	{
		var point = new GameObject( world, true, entity.TypeName ) { WorldTransform = entity.Transform };
		flags.Starts.Add( new( point, entity.TypeName == "info_player_team1" ? FlagMatch.Team.Red : FlagMatch.Team.Blue ) );
	}

	private void AddTeamFlag( BSP.Entity entity, GameObject world )
	{
		bool rogue = PakDir.EndsWith( "rogue", System.StringComparison.OrdinalIgnoreCase );
		var path = Host.AssetPath( PakDir, rogue ? "progs/ctfmodel.mdl" : "progs/flag.mdl", "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( world, true, entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var team = entity.TypeName switch
		{
			"item_flag_team1" => FlagMatch.Team.Red,
			"item_flag_team2" => FlagMatch.Team.Blue,
			_ => FlagMatch.Team.Neutral
		};
		var render = go.AddComponent<SkinnedModelRenderer>();
		render.Model = model;
		render.UseAnimGraph = true;
		var sequence = rogue ? "wave" : "frame";
		render.Animation.Graph = Sandbox.Animation.Graph.Load( $"{path}/{sequence}.loop.ag" );
		render.MaterialGroup = $"Skin {(int)team}";
		var touch = go.AddComponent<BoxCollider>();
		touch.IsTrigger = true;
		touch.Center = Vector3.Up * 37;
		touch.Scale = new Vector3( 32, 32, 74 );
		var flag = go.AddComponent<TeamFlag>();
		flag.Match = flags;
		flag.Team = team;
		flag.TakeSound = Host.AssetPath( PakDir, "sound/misc/flagtk.wav", "vsnd" );
		flag.CaptureSound = Host.AssetPath( PakDir, "sound/misc/flagcap.wav", "vsnd" );
		flag.ReturnSound = Host.AssetPath( PakDir, rogue ? "sound/misc/flagret.wav" : "sound/doors/runetry.wav", "vsnd" );
		flag.ReturnDelay = rogue ? 40 : 15;
		flags.TeamFlags.Add( flag );
		if ( rogue && Host.AssetPath( PakDir, "progs/ctfbase.mdl", "vmdl" ) is { } basePath )
		{
			flag.BaseModel = new GameObject( world, true, "Flag base" ) { WorldTransform = entity.Transform };
			var stand = flag.BaseModel.AddComponent<ModelRenderer>();
			stand.Model = Model.Load( basePath );
			stand.MaterialGroup = render.MaterialGroup;
		}
	}
}
