using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Npcs;

namespace Source1.R2;

public sealed partial class Firearm
{
	const float ThreatMarkerSize = 22f;

	void DrawThreatScope( Painter painter, CameraComponent camera )
	{
		if ( !LocalPlayer || !_aiming || _zoom <= 0 || Script is not { ThreatScopeEnabled: true } script ) return;
		var threshold = Math.Clamp( MathF.Max( script.ThreatScopeZoomStart, script.ThreatScopeZoomEnd ), 0f, 1f );
		if ( _zoom < threshold || HasFullscreenScope( script ) && !IsFullscreenScoped ) return;
		if ( !TryThreatBounds( camera, script, out var min, out var max ) ) return;

		var stroke = MathF.Max( 2f, Screen.Height / 540f );
		var margin = new Vector2( (ThreatMarkerSize + stroke) * 0.5f );
		min = Vector2.Max( min, Vector2.Zero ) + margin;
		max = Vector2.Min( max, new Vector2( Screen.Width, Screen.Height ) ) - margin;
		if ( min.x > max.x || min.y > max.y ) return;

		var marked = new HashSet<GameObject>();
		using var scope = painter.Scope();
		painter.Stroke = Stroke.Solid( Color.Red, stroke );
		painter.Fill = Fill.None;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc.Health <= 0 || !npc.GameObject.IsValid() ) continue;
			var root = npc.GameObject.Root;
			if ( !marked.Add( root ) || !R2Projectile.IsHostileTarget( root, Owner.GameObject ) ) continue;
			var point = R2Projectile.TargetCenter( root );
			var screen = camera.PointToScreenPixels( point, out var behind );
			if ( behind || screen.x < min.x || screen.x > max.x || screen.y < min.y || screen.y > max.y ) continue;
			if ( !ThreatHasLineOfSight( camera.WorldPosition, point, root ) ) continue;
			painter.Rect( new Rect( screen - new Vector2( ThreatMarkerSize * 0.5f ), new Vector2( ThreatMarkerSize ) ) );
		}
	}

	bool TryThreatBounds( CameraComponent camera, WeaponScriptData script, out Vector2 min, out Vector2 max )
	{
		min = max = default;
		var tag1 = script.ThreatScopeBoundsTag1;
		var tag2 = script.ThreatScopeBoundsTag2;
		if ( tag1 is not null || tag2 is not null )
		{
			if ( WeaponModel is not ViewModel view || view.Renderer?.SceneModel.IsValid() != true ) return false;
			if ( !ProjectThreatCorner( camera, view, tag1, out var a ) || !ProjectThreatCorner( camera, view, tag2, out var b ) ) return false;
			min = Vector2.Min( a, b );
			max = Vector2.Max( a, b );
			return true;
		}

		if ( script.ThreatScopeBoundsWidth <= 0 || script.ThreatScopeBoundsHeight <= 0 ) return false;
		var center = new Vector2( Screen.Width, Screen.Height ) * 0.5f;
		var half = center * new Vector2( script.ThreatScopeBoundsWidth, script.ThreatScopeBoundsHeight );
		min = center - half;
		max = center + half;
		return true;
	}

	static bool ProjectThreatCorner( CameraComponent camera, ViewModel view, string tag, out Vector2 screen )
	{
		screen = default;
		var renderer = view.Renderer;
		var port = renderer.Model.Attachments.All.FirstOrDefault( a => a.Name.Equals( tag, StringComparison.OrdinalIgnoreCase ) );
		if ( port is null || renderer.GetAttachmentObject( port.Name ) is not { IsValid: true } attachment ) return false;

		// Use the rendered lens transform, not the raw animation pose.
		screen = camera.PointToScreenPixels( view.DrawnPosition( attachment ), out var behind );
		return !behind && float.IsFinite( screen.x ) && float.IsFinite( screen.y );
	}

	bool ThreatHasLineOfSight( Vector3 eye, Vector3 point, GameObject target )
	{
		var sight = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "ragdoll", "projectile" ).Run();
		if ( !sight.Hit ) return true;
		return sight.GameObject?.Root == target
			|| (sight.GameObject?.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component)?.GameObject?.Root == target;
	}
}