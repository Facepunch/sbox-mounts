using System;

namespace Source1.Hl2;

public abstract partial class Vehicle : ICameraModifier
{
	protected abstract (float PitchZero, float PitchLinear, float RollZero, float RollLinear) ViewCurve { get; }
	bool _walkingThirdPerson, _thirdPerson;
	float _distance;

	void UpdateView( PlayerController driver )
	{
		if ( driver != _localDriver )
		{
			RestoreView();
			_localDriver = driver;
			if ( driver is null ) return;
			_walkingThirdPerson = driver.ThirdPerson;
			driver.ThirdPerson = _thirdPerson;
		}

		if ( driver is null ) return;
		if ( Input.Pressed( "duck" ) && driver.ToggleCameraModeButton != "duck" )
			driver.ThirdPerson = !driver.ThirdPerson;
		_thirdPerson = driver.ThirdPerson;

		var wheel = Input.MouseWheel.y;
		if ( wheel == 0 ) return;
		_distance = (_distance - wheel * 0.03f * (1.1f + _distance)).Clamp( -1, 10 );
		Input.MouseWheel = default;
	}

	void RestoreView()
	{
		if ( _localDriver.IsValid() ) _localDriver.ThirdPerson = _walkingThirdPerson;
		_localDriver = null;
	}

	// Source applies the driver's look angles after filtering chassis tilt. Use the same ray for the gun.
	public override Transform CalculateEyeTransform( PlayerController controller )
	{
		ClampEyes( controller );
		var angles = WorldRotation.Angles();
		var curve = ViewCurve;
		angles.pitch = RemapTilt( angles.pitch, curve.PitchZero, curve.PitchLinear );
		var roll = RemapTilt( angles.roll, curve.RollZero, curve.RollLinear );
		angles.roll = roll.LerpTo( angles.roll, ((MathF.Abs( angles.pitch ) - 60) / 20).Clamp( 0, 1 ) );
		return new( GetEyeTransform().Position, angles.ToRotation() * controller.EyeAngles.ToRotation() );
	}

	static float RemapTilt( float angle, float start, float end )
	{
		var tilt = MathF.Abs( angle );
		if ( tilt >= end ) return angle;
		if ( tilt <= start ) return 0;
		var t = (tilt - start) / (end - start);
		return MathF.CopySign( end * t * t * (3 - 2 * t), angle );
	}

	// The camera can slide along this line without changing the point the server aims at.
	Transform SightLine( PlayerController driver, bool thirdPerson )
	{
		var eyes = CalculateEyeTransform( driver );
		if ( !thirdPerson ) return eyes;

		// Clear the driver and roll cage, but stay below low ceilings.
		var up = TraceCamera( eyes.Position, eyes.Position + Vector3.Up * 44 );
		return up.StartedSolid ? eyes : new Transform( up.EndPosition, eyes.Rotation );
	}

	SceneTraceResult TraceCamera( Vector3 start, Vector3 end ) =>
		Scene.Trace.Ray( start, end ).Size( 8 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water" ).Run();

	// After Sandbox's generic seat orbit, before camera effects.
	int ICameraModifier.CameraOrder => 60;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !_localDriver.IsValid() || camera != Scene.Camera || _localDriver != GetOccupant() ) return;
		var sight = SightLine( _localDriver, _localDriver.ThirdPerson );
		view.Position = sight.Position;
		view.Rotation = sight.Rotation;
		view.ZNear = 6;

		if ( _localDriver.ThirdPerson && Renderer.Model is not null )
		{
			var distance = Renderer.Model.Bounds.Size.Length * (1 + _distance);
			var hit = TraceCamera( sight.Position, sight.Position - sight.Forward * distance );
			if ( !hit.StartedSolid )
				view.Position -= sight.Forward * MathF.Max( 0, hit.Distance - (hit.Hit ? 4 : 0) );
		}

		if ( Gun is null || !Running || camera.RenderExcludeTags.Has( "ui" ) ) return;
		var aim = TargetAngles( sight );
		using var painter = camera.BeginHud();
		Crosshair.Draw( painter, camera.ScreenRect.Size * 0.5f, Gun.Limit( aim ) == aim, 0 );
	}
}
