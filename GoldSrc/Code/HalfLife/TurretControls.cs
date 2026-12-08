using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class TurretControls : MapEntity, Component.IPressable
{
	internal static TurretControls Create( Entity entity, BBox bounds )
	{
		var go = MapBuilder.CreatePoint( entity );
		go.WorldPosition += bounds.Center;
		go.WorldRotation = Rotation.Identity;
		go.NetworkMode = NetworkMode.Object;
		var box = go.AddComponent<BoxCollider>();
		box.Scale = bounds.Size;
		box.IsTrigger = box.Static = true;
		return go.AddComponent<TurretControls>();
	}

	internal BrushTurret Gun => Map?.FindAll( Target ).OfType<BrushTurret>().FirstOrDefault();
	public override void Trigger( GameObject activator = null ) => Gun?.Trigger( activator );
	public override void TurnOn( GameObject activator = null ) => Gun?.TurnOn( activator );
	public override void TurnOff( GameObject activator = null ) => Gun?.TurnOff( activator );
	public override void SetValue( float value, GameObject activator = null ) => Gun?.SetValue( value, activator );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return false;
		Press( e.Source.GetComponentInParent<PlayerController>() );
		return true;
	}

	[Rpc.Host]
	void Press( PlayerController player )
	{
		if ( !player.IsValid() || (Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local)) ) return;
		var eye = player.EyeTransform.Position;
		var point = GetComponent<BoxCollider>().GetWorldBounds().ClosestPoint( eye );
		if ( point.Distance( eye ) > player.ReachLength || Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( player.GameObject ).Run().Hit ) return;
		if ( Gun is { Operator: null } gun ) gun.Trigger( player.GameObject );
	}
}
