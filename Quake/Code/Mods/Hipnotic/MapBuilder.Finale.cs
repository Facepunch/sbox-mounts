namespace Quake;

partial class MapBuilder
{
	private void SetHipnoticEnding( LevelTransition exit )
	{
		var (key, first, second) = FileName.ToLowerInvariant() switch
		{
			"maps/hip1m4.bsp" => ("hip1m4", "Deep within the bowels", "If you can find the source"),
			"maps/hip2m5.bsp" => ("hip2m5", "After destroying the power generator", "After what seems like an eternity"),
			"maps/hipend.bsp" => ("hipend", "After the last echoes", "Congratulations!  You are victorious!"),
			_ => (null, null, null)
		};
		if ( key is null ) return;
		exit.EpisodeText = ReadFinaleText( System.Text.Encoding.ASCII.GetBytes( first ) );
		exit.FollowupText = ReadFinaleText( System.Text.Encoding.ASCII.GetBytes( second ) );
		if ( exit.EpisodeText is null || exit.FollowupText is null )
		{
			string page1 = $"qc_finale_{key}", page2 = key == "hipend" ? "qc_finale_hipend2" : $"qc_finale_{key[..4]}";
			exit.EpisodeText ??= CampaignText( page1 );
			exit.FollowupText ??= CampaignText( page2 );
		}
		exit.CutsceneText = exit.EpisodeText;
		exit.FinaleArt = Host.AssetPath( PakDir, "gfx/finale.lmp", "vtex" );
		if ( Host.MusicPath( PakDir, 2 ) is { } track )
			exit.GameObject.GetOrAddComponent<MapMusic>().EpisodeTrack = track;
	}

	private void AddFinaleView( BSP.File file, BSP.Entity entity, GameObject world )
	{
		if ( entity.GetString( "target" ) is not { Length: > 0 } target ) return;
		var marker = file.Entities.FirstOrDefault( e => e.TargetName == target );
		if ( marker.TargetName is null ) return;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
		{
			WorldPosition = marker.Position,
			WorldRotation = Rotation.From( marker.GetAngles( "mangle" ) ),
			NetworkMode = NetworkMode.Object
		};
		var view = go.AddComponent<Mods.Hipnotic.FinaleView>();
		view.Transition = transition;
		if ( (entity.SpawnFlags & 2) == 0 && entity.GetString( "mdl" ) is { } route
			&& corners.TryGetValue( route, out var first ) && Host.AssetPath( PakDir, "progs/player.mdl", "vmdl" ) is { } model )
		{
			view.PlayerStart = (entity.SpawnFlags & 1) != 0;
			view.Start = first.Position;
			view.Route = ReadRoute( first, e => new Mods.Hipnotic.Decoy.Stop( e.Position, e.GetFloat( "delay" ) ), out var loop );
			view.LoopTo = loop;
			view.Ranger = Model.Load( model );
			view.Run = Sandbox.Animation.Graph.Load( $"{model}/rockrun.loop.ag" );
			view.Idle = Sandbox.Animation.Graph.Load( $"{model}/stand.loop.ag" );
		}
		RegisterInput( entity.TargetName, view, nameof( view.Activate ) );
		RegisterRemoval( entity.TargetName, view );
	}
}
