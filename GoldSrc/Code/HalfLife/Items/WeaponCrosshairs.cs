using Sandbox.Rendering;

namespace GoldSrc.HalfLife;

public abstract partial class StudioWeapon
{
	private HudSprites _crosshairs;

	// Sandbox Mode exposes its HUD visibility policy; other games can draw the weapon HUD directly.
	protected static bool CrosshairVisible()
	{
		var visible = TypeLibrary.GetType( "Sandbox.Hud" )?.GetMethod( "IsVisible" );
		var element = TypeLibrary.GetType( "HudElement" );
		if ( visible is null || element?.IsEnum != true ) return true;
		var crosshair = TypeLibrary.GetEnumDescription( element.TargetType ).FirstOrDefault( e => e.Name == "Crosshair" ).ObjectValue;
		return crosshair is null || visible.InvokeWithReturn<bool>( null, [crosshair] );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !CrosshairVisible() ) return;
		if ( _crosshairs is null )
		{
			if ( ContentMount?.GetByPath( PickupPath ) is not WeaponPickupLoader pickup ) return;
			_crosshairs = pickup.Crosshairs;
		}
		var tier = _crosshairs.Tier( painter.Bounds.Size, "crosshair" );
		var image = _crosshairs.Get( tier, "crosshair" );
		if ( Zoomed ) image = _crosshairs.Get( tier, "zoom" ) ?? image;
		var onTarget = _crosshairs.Get( tier, Zoomed ? "zoom_autoaim" : "autoaim" );
		if ( onTarget is not null && Owner.IsValid() && (Networking.MaxPlayers > 1 || Maps.SuitItem.Skill == 1) )
		{
			var hit = TraceLineOfFire( Owner.EyeTransform.ForwardRay, 8192, 0 ).UseHitboxes().Run().GameObject;
			if ( hit.IsValid() && (hit.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { Health: > 0 }
				|| hit.GetComponentInParent<PlayerController>() is {} player && Maps.MapState.PlayerVitals( player ) is { Health: > 0 }) ) image = onTarget;
		}
		image?.Draw( painter, center, Color.White );
	}
}
