using Sandbox.UI;

namespace IWEngine;

/// <summary>Lies over everything while the menu is open, so that the mouse is free and the clicks don't go anywhere else. It has no looks.</summary>
[Hide]
public sealed class MenuScreen : PanelComponent
{
	const int Above = 900;

	Action _click;
	Action<float> _scroll;

	/// <param name="click">What to do when someone clicks anywhere.</param>
	/// <param name="scroll">What to do when someone turns the wheel.</param>
	internal static GameObject Open( Scene scene, Action click, Action<float> scroll = null )
	{
		using var _ = scene.Push();
		var screen = new GameObject( true, "Menu" ) { Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved };
		screen.AddComponent<ScreenPanel>().ZIndex = Above;
		var menu = screen.AddComponent<MenuScreen>();
		(menu._click, menu._scroll) = (click, scroll);
		return screen;
	}

	protected override void OnTreeFirstBuilt()
	{
		Panel.Style.Width = Panel.Style.Height = Length.Percent( 100 );
		Panel.Style.PointerEvents = PointerEvents.All;
	}

	protected override void OnMouseDown( MousePanelEvent e )
	{
		if ( e.MouseButton == MouseButtons.Left ) _click?.Invoke();
		e.StopPropagation();
	}

	protected override void OnMouseWheel( Vector2 value ) => _scroll?.Invoke( value.y );
}
