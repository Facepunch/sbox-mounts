using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Menu-only. Borrow the Outrider's DATA30 G540 / picture 441 including
// its UVs, alpha ramp and effect material. Never edit the shared material.
public sealed partial class DestroyerPlacement
{
	const float PortUnit = 16 * PcMeshes.Scale;
	const int PortCount = 7;
	struct Engine
	{
		internal ModelRenderer Face, Trail;
		internal Vector3 Center;
		internal float Diameter;
	}
	Engine[] engines;
	OutriderAssets glowSource;
	StarDestroyerBank soundSource;
	SoundHandle rumble;
	float nextBind;

	// G390 planar hexagons and the four circles in G407 picture 904.
	// G407 maps U outwards from the centre seam. The upper and lower
	// triangles slope aft about one mesh unit per unit of height.
	static Vector3 Port( int i )
	{
		if ( i < 3 )
		{
			float x = i == 0 ? 284.3237f : i == 1 ? 374.9101f : 465.6764f;
			return new Vector3( x - 375, -548.9881f + 375, .6086f ) * PortUnit;
		}
		return new Vector3( i <= 4 ? -44 : 44, -138, i % 2 == 1 ? 13 : -12.75f ) * PortUnit;
	}

	ModelRenderer Plane( Model model, string name )
	{
		var obj = new GameObject( GameObject, true, name );
		obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = obj.AddComponent<ModelRenderer>();
		renderer.Model = model;
		return renderer;
	}

	// The unmodified G540 pivot is at the Outrider origin, well ahead of
	// its luminous plane. Center the scaled bounds, including their offset.
	static void Fit( ModelRenderer plane, BBox box, Vector3 center, Rotation rot, float width, float height )
	{
		var scale = new Vector3( 1, width / box.Size.y, height / box.Size.z );
		plane.LocalScale = scale;
		plane.LocalRotation = rot;
		plane.LocalPosition = center - rot * (box.Center * scale);
	}

	void BindEngines( OutriderAssets source )
	{
		glowSource = source;
		var box = source.Glow.Bounds;
		engines = new Engine[PortCount];
		for ( int i = 0; i < engines.Length; i++ )
		{
			ref var e = ref engines[i];
			e.Center = Port( i );
			e.Diameter = (i < 3 ? 51.815f : 14) * PortUnit;
			e.Face = Plane( source.Glow, "Destroyer nozzle" );
			e.Trail = Plane( source.Glow, "Destroyer exhaust" );
			e.Face.SceneObject?.Attributes.Set( "SotePortMask", i < 3 ? 1f : 2f );
			e.Trail.SceneObject?.Attributes.Set( "SotePortMask", 3f );
			var tilt = i < 3 ? 0 : i % 2 == 1 ? 45 : -45;
			var rot = Rotation.FromRoll( tilt ) * Rotation.FromYaw( 90 );
			Fit( e.Face, box, e.Center - Vector3.Left * (i < 3 ? 12 : 240), rot,
				e.Diameter * (i < 3 ? 1.35f : 1.55f), e.Diameter * (i < 3 ? 1.56f : 2.19f) );
		}
	}

	void DrawEngines( Vector3 eye, float time )
	{
		var box = glowSource.Glow.Bounds;
		for ( int i = 0; i < engines.Length; i++ )
		{
			ref var e = ref engines[i];
			var view = (eye - e.Center).Normal;
			float aft = Math.Clamp( -view.y, 0, 1 );
			float pulse = .94f + .06f * MathF.Sin( time * (2.7f + .31f*i) + i*2.4f );
			e.Face.SceneObject?.Attributes.Set( "SoteExhaust", new Vector4( .71f, .93f, 1, pulse * aft ) );
			// A second copy of the same plane runs down the exhaust axis.
			// Turn it toward the observer without rotating the nozzle itself.
			var radial = view.WithY( 0 );
			float side = radial.Length;
			if ( side < .001f )
			{
				e.Trail.SceneObject?.Attributes.Set( "SoteExhaust", new Vector4( 0, 0, 0, 0 ) );
				continue;
			}
			float length = e.Diameter * 1.14f;
			Fit( e.Trail, box, e.Center - Vector3.Left * (length * .36f),
				Rotation.LookAt( radial / side, -Vector3.Left ), e.Diameter, length );
			e.Trail.SceneObject?.Attributes.Set( "SoteExhaust", new Vector4( .25f, .68f, 1, pulse * side * .76f ) );
		}
	}

	void UpdateEngines( CameraComponent view )
	{
		if ( !MountedNpc.IsGameplay( Scene ) || !view.IsValid() ) { StopRumble(); return; }
		if ( soundSource is { Retired: true } || glowSource != null && glowSource.Glow == null ) ReleaseEngines();
		if ( engines == null )
		{
			if ( Time.Now < nextBind ) return;
			nextBind = Time.Now + 1;
			soundSource = StarDestroyerBank.Current();
			if ( soundSource == null || OutriderAssets.Current() is not { Glow: not null } source ) return;
			BindEngines( source );
		}
		var eye = WorldTransform.PointToLocal( view.WorldPosition );
		DrawEngines( eye, Time.Now );
		// One loop per ship. Project onto the main engine row so an
		// approach to either outer nozzle stays within the PC falloff.
		var at = Port( 1 ).WithX( Math.Clamp( eye.x, Port( 0 ).x, Port( 2 ).x ) );
		var position = WorldTransform.PointToWorld( at );
		if ( (view.WorldPosition - position).LengthSquared > 1000000 * PcMeshes.Scale * PcMeshes.Scale )
		{
			StopRumble();
			return;
		}
		if ( rumble == null || rumble.IsStopped )
		{
			if ( soundSource.Rumble == null ) return;
			rumble = Sound.Play( soundSource.Rumble, position );
			if ( rumble == null ) return;
			rumble.Pitch = .625f;
			rumble.Volume = 1;
		}
		rumble.Position = position;
	}

	void StopRumble()
	{
		rumble?.Stop();
		rumble = null;
	}

	void ReleaseEngines()
	{
		StopRumble();
		if ( engines != null )
			foreach ( var e in engines )
			{
				if ( e.Face.IsValid() ) e.Face.GameObject.Destroy();
				if ( e.Trail.IsValid() ) e.Trail.GameObject.Destroy();
			}
		engines = null;
		glowSource = null;
		soundSource = null;
		nextBind = 0;
	}
}
