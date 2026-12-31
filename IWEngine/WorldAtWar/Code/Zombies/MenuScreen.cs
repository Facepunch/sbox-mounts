using Sandbox.UI;

namespace WorldAtWar;

/// <summary>Lies over everything while the menu is open, so that the mouse is free and the clicks don't go anywhere else. It has no looks.</summary>
[Hide]
public sealed class MenuScreen : PanelComponent
{
	const int Above = 900;

	internal static GameObject Open( Scene scene )
	{
		using var _ = scene.Push();
		var screen = new GameObject( true, "World at War Menu" ) { Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved };
		screen.AddComponent<ScreenPanel>().ZIndex = Above;
		screen.AddComponent<MenuScreen>();
		return screen;
	}

	protected override void OnTreeFirstBuilt()
	{
		Panel.Style.Width = Panel.Style.Height = Length.Percent( 100 );
		Panel.Style.PointerEvents = PointerEvents.All;
	}

	protected override void OnMouseDown( MousePanelEvent e )
	{
		if ( e.MouseButton == MouseButtons.Left ) ZombiesMode.Current?.Click();
		e.StopPropagation();
	}
}
