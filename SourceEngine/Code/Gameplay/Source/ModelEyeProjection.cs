using System;

namespace Source1;

internal sealed class ModelEyeProjection( SkinnedModelRenderer _renderer, ModelFlexRules _rules )
{
	GpuBuffer<Vector4> _eyeBuffer;
	SceneObject _eyeObject;
	Vector4[] _eyeAxes;
	internal Vector2[] LidAxes { get; private set; }

	internal bool Update( Vector3? lookTarget, float pitch, float yaw, Vector3? localTarget = null )
	{
		var eyes = _rules.Eyes;
		if ( eyes.Length == 0 || _renderer.GetAttachment( "eyes" ) is not { } attachment ) return false;
		var local = lookTarget.HasValue ? attachment.PointToLocal( lookTarget.Value ) : localTarget ?? Vector3.Forward * 128;
		local.x = MathF.Max( local.x, 6 );
		float distance = local.Length;
		local /= distance;

		var offset = Rotation.From( new Angles( pitch, yaw, 0 ) ).Forward.WithX( 0 );
		local = (local + offset * (local.x * local.x)).Normal;
		float limit = _rules.MaxEyeDeflection;
		if ( local.x < limit )
			local = (local.WithX( 0 ).Normal * MathF.Sqrt( 1 - limit * limit )).WithX( limit );
		var target = attachment.PointToWorld( local * distance );

		// Keep the original two axes per eye first for regular Eyes materials.
		_eyeAxes ??= new Vector4[5 * eyes.Length];
		LidAxes ??= new Vector2[eyes.Length];
		bool changed = false;
		for ( int i = 0; i < eyes.Length; i++ )
		{
			var eye = eyes[i];
			var hasBone = _renderer.TryGetBoneTransform( eye.Bone, out var bone );
			var direction = hasBone
				? (bone.PointToLocal( target ) - eye.Origin).Normal : eye.Forward;
			var (forward, right, up) = ModelFlexRules.Eye.GetAxes( direction, eye.Up, eye.Offset );
			var u = new Vector4( -right * eye.Scale, 0 );
			var v = new Vector4( -up * eye.Scale, 0 );
			changed |= u != _eyeAxes[2 * i] || v != _eyeAxes[2 * i + 1];
			_eyeAxes[2 * i] = u;
			_eyeAxes[2 * i + 1] = v;
			int sphere = 2 * eyes.Length + 3 * i;
			var center = hasBone ? new Vector4( bone.PointToWorld( eye.Origin ), MathF.Abs( bone.Scale.x ) ) : default;
			var worldU = hasBone ? new Vector4( bone.Rotation * -right * eye.Scale, 0 ) : default;
			var worldV = hasBone ? new Vector4( bone.Rotation * -up * eye.Scale, 0 ) : default;
			changed |= center != _eyeAxes[sphere] || worldU != _eyeAxes[sphere + 1] || worldV != _eyeAxes[sphere + 2];
			_eyeAxes[sphere] = center;
			_eyeAxes[sphere + 1] = worldU;
			_eyeAxes[sphere + 2] = worldV;
			LidAxes[i] = new( Vector3.Dot( up, eye.Up ), Vector3.Dot( forward, eye.Up ) );
		}
		if ( !changed && _eyeBuffer.IsValid() && _eyeObject == _renderer.SceneObject ) return false;
		_eyeObject = _renderer.SceneObject;
		_eyeBuffer ??= new( _eyeAxes.Length, debugName: "Source eye projections" );
		_eyeBuffer.SetData( _eyeAxes.AsSpan() );
		_renderer.Attributes.Set( "SourceEyeAxes", _eyeBuffer );
		_renderer.Attributes.Set( "SourceEyeSphereOffset", 2 * eyes.Length );
		_renderer.Attributes.Set( "SourceEyeTracking", true );
		return true;
	}

	internal void Clear()
	{
		if ( _eyeBuffer is null ) return;
		if ( _renderer.IsValid() )
		{
			_renderer.Attributes.Set( "SourceEyeTracking", false );
			_renderer.Attributes.Set( "SourceEyeSphereOffset", 0 );
			_renderer.Attributes.Set( "SourceEyeAxes", (GpuBuffer)null );
		}
		_eyeBuffer.Dispose();
		_eyeBuffer = null;
	}
}
