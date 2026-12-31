using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Menu only. Keep Sandbox placement's search radius proportional to the
// crosshair trace, not a 122879-unit capital ship. The live hull stays 1:1.
public sealed partial class DestroyerPlacement : Component
{
	internal const float PreviewScale = .001f;
	[Sync( SyncFlags.FromHost )] public bool Placed { get; private set; }
	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || Placed || StarDestroyerBank.Current()?.Hull is not {} model ) return;
		Placed = true;
		var b = model.Bounds;
		var seed = WorldPosition + Vector3.Up * (b.Mins.z * PreviewScale);
		// Default for aimed surfaces and tool placement. Preserve the
		// original upright orientation and rest the full hull on the hit.
		WorldPosition = seed - Vector3.Up * b.Mins.z;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.Active ) continue;
			var eye = pc.EyeTransform.Position;
			var ray = seed - eye;
			// Only a sky miss ends at the normal menu trace length. Match
			// the original endpoint, never just the nearest connected player.
			if ( Math.Abs( ray.Length - 2048 ) > 6 || ray.z <= 0 ||
				pc.EyeTransform.Forward.Dot( ray.Normal ) < .97f ) continue;
			var trace = Scene.Trace.Ray( eye, seed + ray.Normal * 4 ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "player" ).Run();
			if ( trace.Hit || trace.StartedSolid ) continue;
			var flat = ray.WithZ( 0 );
			var facing = flat.Length > 1 ? Rotation.LookAt( flat.Normal ) : Rotation.FromYaw( pc.EyeAngles.yaw );
			// Angle the long axis away so the firing anchor stays near the
			// 5000 PC unit acquisition radius, including the off-centre hull.
			facing *= Rotation.FromYaw( -54 );
			var center = eye + ray.Normal * 65536;
			center.z = Math.Max( center.z, eye.z + b.Size.z * .5f + 4096 );
			var origin = center - facing * b.Center;
			var clear = Scene.Trace.Box( b, origin, origin + Vector3.Up ).Rotated( facing )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( clear.Hit || clear.StartedSolid ) continue;
			WorldRotation = facing;
			WorldPosition = origin;
			break;
		}
	}

	// First active placement handles the shared view. No camera components
	// or callbacks survive the last ship.
	CameraComponent camera;
	float previous, applied;
	bool changed;

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor ) return;
		if ( camera != Scene.Camera ) { Restore(); camera = Scene.Camera; }
		UpdateEngines( camera );
		if ( !camera.IsValid() ) return;
		if ( changed && camera.ZFar != applied ) changed = false;
		if ( !changed ) previous = camera.ZFar;
		float needed = previous;
		bool first = true;
		foreach ( var ship in Scene.GetAllComponents<DestroyerPlacement>() )
		{
			if ( !ship.Active ) continue;
			if ( first && ship != this ) { Restore(); return; }
			first = false;
			var model = ship.GetComponent<ModelRenderer>()?.Model;
			if ( model == null ) continue;
			var bounds = model.Bounds.Transform( ship.WorldTransform );
			var dir = camera.WorldRotation.Forward;
			var edge = new Vector3( dir.x > 0 ? bounds.Maxs.x : bounds.Mins.x,
				dir.y > 0 ? bounds.Maxs.y : bounds.Mins.y, dir.z > 0 ? bounds.Maxs.z : bounds.Mins.z );
			needed = Math.Max( needed, (edge - camera.WorldPosition).Dot( dir ) + 1024 );
		}
		if ( first ) { Restore(); return; }
		// Round up to keep projection changes infrequent.
		float limit = needed <= previous ? previous : MathF.Ceiling( needed / 8192 ) * 8192;
		if ( camera.ZFar != limit ) camera.ZFar = limit;
		applied = camera.ZFar;
		changed = applied != previous;
	}

	void Restore()
	{
		if ( changed && camera.IsValid() && camera.ZFar == applied ) camera.ZFar = previous;
		changed = false;
	}
	protected override void OnDisabled() { ReleaseEngines(); Restore(); }
	protected override void OnDestroy() { ReleaseEngines(); Recall(); Restore(); }
}
