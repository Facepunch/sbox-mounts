using Sandbox;
using System;

namespace BlueCastle;

// The native door pivot stays at its hinge. Keep the collider on the
// same object as the renderer so the two move as a unit.
public sealed class ShopDoor : Component, Component.IPressable
{
	[Property] public Vector3 Travel { get; set; }
	[Property] public ShopDoor Partner { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Opening { get; set; }

	internal Action ClearBarricade { get; set; }
	Transform rest;
	Vector3 center;
	float travelTime, angle, fraction, hold;
	float radius;

	internal static ShopDoor Attach( GameObject leaf, Model model )
	{
		var door = leaf.AddComponent<ShopDoor>();
		// Districts are still disabled while their meshes are attached.
		var size = model.Bounds.Size;
		if ( leaf.Name.StartsWith( "garage_door_" ) ) door.Travel = Vector3.Up * (size.z + 2);
		if ( leaf.Name is "gate_military_02" or "gate_policeparkade" or "door_steel_sliding" or "policestation_celldoor" )
			door.Travel = Vector3.Right * (size.y + 2);
		return door;
	}

	protected override void OnStart()
	{
		rest = LocalTransform;
		var bounds = GetComponent<ModelRenderer>().Model.Bounds;
		center = bounds.Center;
		radius = MathF.Max( 48, bounds.Size.WithZ( 0 ).Length );
		travelTime = Travel.Length > 100 ? 1.5f : 0.7f;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> Opening ? null : new IPressable.Tooltip( ClearBarricade is null ? "Open" : "Clear barricade and open", "touch_app", null );

	bool IPressable.CanPress( IPressable.Event e ) => !Opening && e.Source.IsValid();

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Opening || !e.Source.IsValid() ) return false;
		var user = e.Source.GameObject;
		if ( Simulate ) return Open( user );
		var controller = user.GetComponentInParent<PlayerController>();
		if ( !controller.IsValid() ) return false;
		RequestOpen( controller.GameObject );
		return true;
	}

	[Rpc.Host]
	void RequestOpen( GameObject user )
	{
		if ( !user.IsValid() || user.Network.Owner != Rpc.Caller || Opening ) return;
		var player = user.GetComponent<PlayerController>();
		var collider = GetComponent<ModelCollider>();
		if ( !player.IsValid() || !collider.IsValid() ) return;
		var eye = player.EyePosition;
		var point = collider.FindClosestPoint( eye );
		if ( eye.Distance( point ) > player.ReachLength ) return;
		var hit = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( user ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && hit.GameObject != GameObject ) return;
		Open( user );
	}

	bool Open( GameObject user )
	{
		if ( !user.IsValid() || WorldTransform.PointToWorld( center ).Distance( user.WorldPosition ) > 160 + radius ) return false;
		ClearBarricade?.Invoke();
		ClearBarricade = null;
		Begin( user.WorldPosition );
		if ( Partner.IsValid() ) Partner.Begin( user.WorldPosition );
		return true;
	}

	void Begin( Vector3 user )
	{
		if ( fraction == 0 && Travel.LengthSquared == 0 )
		{
			var approach = WorldTransform.PointToLocal( user );
			angle = Vector3.Cross( center, approach ).z >= 0 ? -90 : 90;
		}
		Opening = true;
		hold = 3;
	}

	bool Occupied( Vector3 point )
	{
		var closed = GameObject.Parent.WorldTransform.PointToWorld( rest.PointToWorld( center ) );
		return point.Distance( closed ) < radius + 32;
	}

	// Streamed city cells live on each client.
	bool Simulate => Networking.IsHost || GameObject.Parent.NetworkMode == NetworkMode.Never;

	protected override void OnFixedUpdate()
	{
		if ( (!Opening && fraction == 0) || !Simulate ) return;
		if ( fraction >= 1 || !Opening )
		{
			hold -= Time.Delta;
			if ( hold <= 0 )
			{
				Opening = false;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					var point = player.WorldPosition + Vector3.Up * 36;
					if ( !Occupied( point ) && (!Partner.IsValid() || !Partner.Occupied( point )) ) continue;
					Opening = true;
					hold = 0.5f;
					break;
				}
			}
		}

		fraction = Math.Clamp( fraction + (Opening ? 1 : -1) * Time.Delta / travelTime, 0, 1 );
		float t = fraction * fraction * (3 - 2 * fraction);
		LocalPosition = rest.Position + rest.Rotation * (Travel * t);
		LocalRotation = rest.Rotation * Rotation.FromYaw( angle * t );
	}
}
