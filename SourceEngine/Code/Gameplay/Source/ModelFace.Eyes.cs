namespace Source1;

internal sealed partial class ModelFace
{
	ModelEyeProjection _eyes;
	Vector2[] _lidAxes => _eyes?.LidAxes;

	bool UpdateEyes( Vector3? lookTarget )
	{
		_eyes ??= new( _renderer, _rules );
		float Control( string name ) => _indices.TryGetValue( name, out int i ) ? _controls[i] : 0;
		return _eyes.Update( lookTarget, Control( "eyes_updown" ), Control( "eyes_rightleft" ) );
	}

	void ClearEyes()
	{
		_eyes?.Clear();
		_eyes = null;
	}
}
