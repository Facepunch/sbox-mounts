using GoldSrc.Maps;
using Sandbox.Rendering;

namespace GoldSrc.DayOfDefeat;

[Hide]
public sealed class ObjectiveHud : Component
{
	[Property] public List<DemolitionTarget> DemolitionSites { get; set; } = [];
	[Property] public List<CaptureArea> CaptureAreas { get; set; } = [];

	// The retail HUD draws into 64-pixel cells. Area icons sit above the main 84-pixel panel.
	const int CellSize = 64;
	const int MainPanelHeight = 84;

	protected override void OnPreRender()
	{
		if ( Scene.Camera is not { IsValid: true } camera ||
			Sandbox.Mounting.Directory.Get( "dod" ) is not DayOfDefeatMount { IsMounted: true } mount ) return;

		var participant = camera.GetComponentInParent<DayOfDefeatPlayer>() ??
			Scene.GetAllComponents<DayOfDefeatPlayer>().FirstOrDefault( candidate => !candidate.IsProxy &&
				(candidate.Network.Owner == Connection.Local ||
					(!Networking.IsActive && candidate.GetComponent<PlayerController>() is { UseCameraControls: true })) );
		if ( participant is not { IsValid: true, Active: true, IsProxy: false } ||
			participant.Team is not (ObjectiveTeam.Allies or ObjectiveTeam.Axis) ||
			participant.GetComponent<PlayerController>() is not { Active: true } player ||
			MapState.PlayerVitals( player ) is not { Health: > 0 } ) return;

		using var hud = camera.BeginHud();
		hud.BlendMode = Sandbox.BlendMode.Lighten;
		var height = camera.ScreenRect.Height;
		if ( participant.CarriedObjective is { IsValid: true } item && item.Map?.GameObject == GameObject )
			DrawSprite( hud, mount, item.HudSprite, new Vector2( CellSize, (int)(height / 2) - CellSize / 2 ) );

		if ( !RoundState.IsPlaying( GetComponent<MapState>() ) ) return;

		var areaPosition = new Vector2( 10, height - MainPanelHeight - 2 * CellSize );
		foreach ( var area in CaptureAreas )
			if ( area.IsValid() && area.ShowsHintTo( participant, player ) ) DrawSprite( hud, mount, area.HudSprite, areaPosition );
		foreach ( var site in DemolitionSites )
			if ( site.IsValid() && site.ShowsHintTo( player ) ) DrawSprite( hud, mount, site.HudSprite, areaPosition );
	}

	static void DrawSprite( Painter painter, DayOfDefeatMount mount, string name, Vector2 origin )
	{
		if ( string.IsNullOrEmpty( name ) ||
			mount.GetIndexedSprite( name )?.Animations[0].Frames[0].Texture is not { IsError: false } texture ) return;
		painter.Texture( texture, new Rect( origin, new Vector2( texture.Width, texture.Height ) ), filter: FilterMode.Point );
	}
}
