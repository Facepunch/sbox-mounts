using System;

namespace Descent;

// GAME.C grow_window, shrink_window and toggle_cockpit. The saved window
// belongs to this client and survives boarding another ship.
internal sealed class PyroWindow
{
	internal const float Scale = 0.9f;
	internal bool Cockpit { get; private set; } = true;
	internal int Width { get; private set; } = 320;
	internal int Height { get; private set; } = 147;
	internal bool Status => !Cockpit && Height <= 147;
	internal Rect View
	{
		get
		{
			if ( !Status ) return new Rect( 0, 0, 320, 200 );
			const float available = 200 - 53 * Scale;
			float h = Height * available / 147;
			return new Rect( (320 - Width) / 2, (available - h) / 2, Width, h );
		}
	}

	internal void Change( int delta )
	{
		if ( delta == 0 ) { Cockpit = !Cockpit; return; }
		if ( Cockpit ) { Width = 320; Height = 147; Cockpit = false; if ( delta < 0 ) return; }
		if ( delta > 0 )
		{
			if ( Height >= 147 ) { Width = 320; Height = 200; return; }
			Width = Math.Min( 320, Width + 24 );
			Height = Math.Min( 147, Height + 12 );
		}
		else if ( Height == 200 ) Height = 147;
		else if ( Width > 160 ) { Width = Math.Max( 160, Width - 24 ); Height -= 12; }
	}
}

public sealed partial class PyroGX : ICameraModifier
{
	// Player.Camera.cs applies a world-up seat orbit at order 50. The Pyro
	// turns with the same mouse input, so follow its rolled frame once.
	int ICameraModifier.CameraOrder => 51;
	bool _chase;
	void ShowHull( bool show )
	{
		if ( _hull.IsValid() && _hull.SceneObject.IsValid() && _hull.SceneObject.RenderingEnabled != show )
			_hull.SceneObject.RenderingEnabled = show;
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !_entered || camera != Scene.Camera ) return;
		_chase = false;
		if ( !_seated.IsValid() || !_seated.ThirdPerson || Data?.Ship == null ) return;
		if ( FinishState != 0 || _escapeLevel.IsValid() )
		{
			var eye = CalculateEyeTransform( _seated );
			view.Position = eye.Position;
			view.Rotation = eye.Rotation;
			return;
		}

		var rotation = WorldRotation;
		var start = WorldPosition;
		var desired = start + rotation.Up * 40 + rotation.Backward * 200;
		var trace = Scene.Trace.FromTo( start, desired ).Radius( 8 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _seated.GameObject ).Run();
		var position = trace.Hit ? trace.EndPosition + (start - desired).Normal * 4 : desired;
		// When a wall leaves no room behind the hull, use the seat eye until clear.
		_chase = !trace.StartedSolid && (position - start).Dot( rotation.Backward ) > Radius + camera.ZNear;
		view.Position = _chase ? position : start;
		view.Rotation = rotation;
	}

	Vector2 AimPoint( CameraComponent camera )
	{
		var start = WorldPosition;
		var trace = Scene.Trace.FromTo( start, start + WorldRotation.Forward * camera.ZFar )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _seated.GameObject ).Run();
		return camera.PointToScreenNormal( trace.EndPosition ) * new Vector2( 320, 200 );
	}

	float _hintEnd;
	internal bool HudHint => Time.Now < _hintEnd;

	void ReadHudKeys()
	{
		if ( GameMount.Current?.Window is not { } window ) return;
		int key;
		if ( Input.Keyboard.Pressed( "F3" ) ) key = 0;
		else if ( Input.Keyboard.Pressed( "=" ) || Input.Keyboard.Pressed( "plus" ) || Input.Keyboard.Pressed( "KP_PLUS" ) ) key = 1;
		else if ( Input.Keyboard.Pressed( "-" ) || Input.Keyboard.Pressed( "KP_MINUS" ) ) key = -1;
		else return;
		_hintEnd = window.Cockpit && key != 0 ? Time.Now + 3 : 0;
		window.Change( key );
	}

	CameraComponent _hudCamera;
	Matrix? _previousProjection, _appliedProjection;
	void ReleaseHudProjection()
	{
		if ( _hudCamera.IsValid() && Nullable.Equals( _hudCamera.CustomProjectionMatrix, _appliedProjection ) )
			_hudCamera.CustomProjectionMatrix = _previousProjection;
		_hudCamera = null;
		_previousProjection = _appliedProjection = null;
	}

	void ProjectWindow( CameraComponent camera, Rect view )
	{
		if ( _hudCamera != camera ) ReleaseHudProjection();
		if ( _hudCamera == null || !Nullable.Equals( camera.CustomProjectionMatrix, _appliedProjection ) )
			_previousProjection = camera.CustomProjectionMatrix;
		_hudCamera = camera;
		var projection = _previousProjection ?? camera.ProjectionMatrix;
		// SETUP.ASM preserves pixel aspect as the shorter axis shrinks.
		float scale = Math.Min( view.Width / 320, view.Height / 200 );
		projection.M11 *= scale;
		projection.M22 *= scale;
		projection.M23 = projection.M43 * (1 - view.Center.y / 100);
		_appliedProjection = projection;
		camera.CustomProjectionMatrix = projection;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( FinishState == 5 && (_entered || LocalWalker) && SimulationOwner.IsValid() )
			SimulationOwner.RoundView( this );
		var camera = Scene.Camera;
		bool visible = _entered && camera.IsValid() && FinishState == 0 && Data?.Ship is not null &&
			!ExternalView && !(_escapeLevel.IsValid() && _escapeLevel.ExitPhase == EscapePhase.None);
		bool chase = visible && _chase && _seated.IsValid() && _seated.ThirdPerson;
		if ( _entered ) ShowHull( !PilotExploded && (chase || ExternalView ||
			(FinishState == 5 && Data?.Ship != null && ExitEye.Distance( WorldPosition ) > Radius)) );
		if ( visible && !chase && GameMount.Current.Window.Status ) ProjectWindow( camera, GameMount.Current.Window.View );
		else ReleaseHudProjection();
		if ( visible ) GameMount.Current.GetCockpit().Draw( camera, this, chase ? AimPoint( camera ) : null );
		else if ( (_entered || LocalWalker) && camera.IsValid() && FinishState is not (0 or 5) ) DrawResult( camera );
	}
}
