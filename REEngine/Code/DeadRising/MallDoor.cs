using Sandbox;
using System;

namespace REEngine.DeadRising;

public sealed class MallDoor : Component, Component.IPressable
{
	[Property] public Vector3 Slide { get; set; }
	[Property] public Vector3 Hinge { get; set; }
	[Property] public MallDoor Partner { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Opening { get; set; }

	Transform rest;
	Vector3 center;
	float angle, fraction, hold, radius;

	protected override void OnStart()
	{
		rest = LocalTransform;
		var bounds = GetComponent<ModelRenderer>().Model.Bounds;
		center = bounds.Center;
		radius = MathF.Max( 48, bounds.Size.WithZ( 0 ).Length );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> Opening ? null : new IPressable.Tooltip( "Open", "touch_app", null );

	bool IPressable.CanPress( IPressable.Event e ) => !Opening && e.Source.IsValid();

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Opening || !e.Source.IsValid() ) return false;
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
		if ( !user.IsValid() || WorldTransform.PointToWorld( center ).Distance( user.WorldPosition ) > 160 + radius ) return false;
		Begin( user.WorldPosition );
		if ( Partner.IsValid() ) Partner.Begin( user.WorldPosition );
		return true;
	}

	void Begin( Vector3 user )
	{
		if ( fraction == 0 && Slide.LengthSquared == 0 )
		{
			var approach = WorldTransform.PointToLocal( user );
			angle = Vector3.Cross( center - Hinge, approach - Hinge ).z >= 0 ? -90 : 90;
		}
		Opening = true;
		hold = 3;
	}

	bool Occupied( Vector3 point )
	{
		var closed = GameObject.Parent.WorldTransform.PointToWorld( rest.PointToWorld( center ) );
		return point.Distance( closed ) < radius + 32;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Opening && fraction == 0 )
		{
			if ( Slide.LengthSquared == 0 ) return;
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !Occupied( player.WorldPosition + Vector3.Up * 36 ) ) continue;
				Open( player.GameObject );
				break;
			}
			if ( !Opening ) return;
		}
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

		fraction = Math.Clamp( fraction + (Opening ? 1 : -1) * Time.Delta * 1.5f, 0, 1 );
		float t = fraction * fraction * (3 - 2 * fraction);
		var turn = Rotation.FromYaw( angle * t );
		LocalPosition = rest.Position + rest.Rotation * (Hinge - turn * Hinge + Slide * t);
		LocalRotation = rest.Rotation * turn;
	}
}
