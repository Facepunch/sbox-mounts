using System;

namespace Source1;

internal sealed partial class ModelFace
{
	GpuBuffer<Vector4> _eyeBuffer;
	SceneObject _eyeObject;
	Vector4[] _eyeAxes;
	Vector2[] _lidAxes;

	bool UpdateEyes( Vector3? lookTarget )
	{
		var eyes = _rules.Eyes;
		if ( eyes.Length == 0 || _renderer.GetAttachment( "eyes" ) is not { } attachment ) return false;
		var local = lookTarget.HasValue ? attachment.PointToLocal( lookTarget.Value ) : Vector3.Forward * 128;
		local.x = MathF.Max( local.x, 6 );
		float distance = local.Length;
		local /= distance;

		float Control( string name ) => _indices.TryGetValue( name, out int i ) ? _controls[i] : 0;
		var offset = Rotation.From( new Angles( Control( "eyes_updown" ), Control( "eyes_rightleft" ), 0 ) ).Forward.WithX( 0 );
		local = (local + offset * (local.x * local.x)).Normal;
		float limit = _rules.MaxEyeDeflection;
		if ( local.x < limit )
			local = (local.WithX( 0 ).Normal * MathF.Sqrt( 1 - limit * limit )).WithX( limit );
		var target = attachment.PointToWorld( local * distance );

		_eyeAxes ??= new Vector4[2 * eyes.Length];
		_lidAxes ??= new Vector2[eyes.Length];
		bool changed = false;
		for ( int i = 0; i < eyes.Length; i++ )
		{
			var eye = eyes[i];
			var direction = _renderer.TryGetBoneTransform( eye.Bone, out var bone )
				? (bone.PointToLocal( target ) - eye.Origin).Normal : eye.Forward;
			var (forward, right, up) = ModelFlexRules.Eye.GetAxes( direction, eye.Up, eye.Offset );
			var u = new Vector4( -right * eye.Scale, 0 );
			var v = new Vector4( -up * eye.Scale, 0 );
			changed |= u != _eyeAxes[2 * i] || v != _eyeAxes[2 * i + 1];
			_eyeAxes[2 * i] = u;
			_eyeAxes[2 * i + 1] = v;
			_lidAxes[i] = new( Vector3.Dot( up, eye.Up ), Vector3.Dot( forward, eye.Up ) );
		}
		if ( !changed && _eyeBuffer.IsValid() && _eyeObject == _renderer.SceneObject ) return false;
		_eyeObject = _renderer.SceneObject;
		_eyeBuffer ??= new( _eyeAxes.Length, debugName: "Source eye projections" );
		_eyeBuffer.SetData( _eyeAxes.AsSpan() );
		_renderer.Attributes.Set( "SourceEyeAxes", _eyeBuffer );
		_renderer.Attributes.Set( "SourceEyeTracking", true );
		return true;
	}

	void ClearEyes()
	{
		if ( _eyeBuffer is null ) return;
		if ( _renderer.IsValid() )
		{
			_renderer.Attributes.Set( "SourceEyeTracking", false );
			_renderer.Attributes.Set( "SourceEyeAxes", (GpuBuffer)null );
		}
		_eyeBuffer.Dispose();
		_eyeBuffer = null;
	}
}
