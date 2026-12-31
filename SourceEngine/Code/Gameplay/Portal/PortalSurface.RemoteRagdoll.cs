using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	// ModelPhysics normally pulls each remote limb towards a world-space
	// target over several steps. In an opening those targets can be in
	// another room. Follow the owner's bone poses directly until clear.
	sealed class RemoteRagdoll
	{
		public readonly ModelPhysics Model;
		readonly List<(Rigidbody Limb, PhysicsBody Body, bool Controller)> _bones = [];
		readonly IDisposable _step, _animate;
		readonly PortalSurface _entry;
		Vector3 _previous;

		public RemoteRagdoll( PortalSurface entry, ModelPhysics model )
		{
			Model = model;
			_entry = entry;
			foreach ( var part in model.Bodies )
			{
				var body = part.Component.PhysicsBody;
				if ( body.BodyType != PhysicsBodyType.Dynamic ) continue;
				_bones.Add( (part.Component, body, body.UseController) );
				body.UseController = false;
				body.BodyType = PhysicsBodyType.Keyframed;
			}

			if ( _bones.Count == 0 ) return;
			_step = model.Scene.AddHook( GameObjectSystem.Stage.PhysicsStep, -1, BeforeStep,
				nameof( PortalSurface ), "Track remote ragdoll crossings" );
			_animate = model.Scene.AddHook( GameObjectSystem.Stage.UpdateBones, -1, UpdatePose,
				nameof( PortalSurface ), "Keep remote ragdoll bones in one room" );
		}

		void BeforeStep()
		{
			if ( _bones[0].Body.IsValid() ) _previous = _bones[0].Body.Position;
		}

		void UpdatePose()
		{
			if ( !Model.IsValid() || !Model.IsProxy || !_entry.IsLinked || !_bones[0].Body.IsValid() ) return;
			var now = _bones[0].Body.Position;
			var distance = now.DistanceSquared( _previous );
			var crossed = _entry.ThroughPoint( _previous ).DistanceSquared( now ) < distance ||
				_entry.Linked.ThroughPoint( _previous ).DistanceSquared( now ) < distance;

			// Interpolation spans both rooms on the transfer step. Sleeping
			// bones can also retain an old step after ownership changes.
			// In either case use the current replicated physics pose.
			var renderer = Model.Renderer;
			if ( !renderer.IsValid() || !renderer.SceneModel.IsValid() ) return;
			var world = Model.WorldTransform;
			foreach ( var part in Model.Bodies )
			{
				var limb = part.Component;
				if ( !limb.IsValid() || limb.PhysicsBody is not { IsValid: true } body ) continue;
				if ( !crossed && !body.Sleeping ) continue;
				var pose = body.Transform.WithScale( limb.WorldScale );
				if ( limb.WorldTransform == pose ) continue;
				limb.WorldTransform = pose;
				renderer.SceneModel.SetBoneOverride( part.Bone, world.ToLocal( pose ) );
			}
		}

		public void Release( PortalSurface closing )
		{
			_step?.Dispose();
			_animate?.Dispose();
			// The owner's final pose can arrive after the wall becomes solid.
			// Clear it as one hull before the local joints become dynamic.
			var offset = Vector3.Zero;
			if ( closing is not null && Model.IsValid() && Model.IsProxy )
			{
				BBox? bounds = null;
				foreach ( var (_, body, _) in _bones )
					if ( body.IsValid() ) bounds = bounds?.AddBBox( body.GetBounds() ) ?? body.GetBounds();
				if ( bounds is { } hull )
				{
					var local = hull.Transform( closing.Aperture.ToLocal( global::Transform.Zero ) );
					if ( local.Mins.x <= -SurfaceOffset && local.Overlaps( closing.TouchBox ) )
						offset = closing.WorldRotation.Forward * EjectionDepth( local );
				}
			}

			foreach ( var (limb, body, controller) in _bones )
			{
				if ( !body.IsValid() ) continue;
				if ( offset != Vector3.Zero ) body.Position += offset;
				if ( limb.IsValid() && limb.MotionEnabled ) body.BodyType = PhysicsBodyType.Dynamic;
				body.UseController = controller;
			}
		}
	}
}
