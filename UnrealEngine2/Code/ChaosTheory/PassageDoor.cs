using Sandbox;
using System;

namespace UnrealEngine2.ChaosTheory;

// Sandbox doors use the mesh and its collider together. No mission state,
// access checks or links to the original game's event graph are required.
public sealed class PassageDoor : Component, Component.IPressable
{
	[Property] public Vector3 Slide { get; set; }
	[Property] public float FrontYaw { get; set; }
	[Property] public float BackYaw { get; set; }
	[Property] public PassageDoor[] Linked { get; set; } = [];

	Transform closed;
	Vector3 center;
	float reach, yaw, progress, hold;
	[Sync( SyncFlags.FromHost )] private bool Opening { get; set; }

	protected override void OnStart()
	{
		closed = LocalTransform;
		var bounds = GetComponent<ModelRenderer>().Model.Bounds;
		center = bounds.Center;
		var size = bounds.Size * WorldScale;
		reach = Math.Clamp( size.WithZ( 0 ).Length, 36, 110 );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> Opening ? null : new IPressable.Tooltip( "Open", "touch_app", null );

	bool IPressable.CanPress( IPressable.Event e ) => !Opening && e.Source.IsValid();

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !e.Source.IsValid() || Opening ) return false;
		var user = e.Source.GameObject;
		if ( Networking.IsHost ) return Open( user );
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
		if ( !user.IsValid() || (WorldTransform.PointToWorld( center ) - user.WorldPosition).Length > 160 + reach ) return false;
		if ( progress == 0 && (FrontYaw != 0 || BackYaw != 0) )
		{
			// Swing away from the user, even if the door's hinge is mirrored.
			float Distance( float angle ) => (WorldTransform.PointToWorld( Rotation.FromYaw( angle ) * center ) - user.WorldPosition).LengthSquared;
			yaw = Distance( FrontYaw ) > Distance( BackYaw ) ? FrontYaw : BackYaw;
		}
		Begin();
		foreach ( var panel in Linked )
			if ( panel.IsValid() ) panel.Begin();
		return true;
	}

	void Begin()
	{
		Opening = true;
		hold = 3;
	}

	bool Near( Vector3 point )
	{
		var from = GameObject.Parent.WorldTransform.PointToWorld( closed.PointToWorld( center ) );
		return (from - point).Length < reach + 38;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || (!Opening && progress == 0) ) return;
		if ( progress > 0 && (!Opening || progress >= 1) )
		{
			hold -= Time.Delta;
			if ( hold <= 0 )
			{
				Opening = false;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					var point = player.WorldPosition + Vector3.Up * 36;
					if ( !Near( point ) && !Array.Exists( Linked, panel => panel.IsValid() && panel.Near( point ) ) ) continue;
					Opening = true;
					hold = 0.5f;
					break;
				}
			}
		}

		progress = Math.Clamp( progress + (Opening ? 1 : -1) * Time.Delta * 1.5f, 0, 1 );
		float t = progress * progress * (3 - 2 * progress);
		LocalPosition = closed.Position + Slide * t;
		LocalRotation = closed.Rotation * Rotation.FromYaw( yaw * t );
	}
}
