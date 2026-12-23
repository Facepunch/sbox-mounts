using System;

namespace CrueltySquad;

/// <summary>
/// Godot has no auto exposure here, but s&box cameras often do (the sandbox camera brightens up to 3×), which would lift
/// the game's blacks back up. As it goes dark the camera's exposure is held to its minimum; its own limit is put back after.
/// </summary>
sealed class ExposureHold
{
	Tonemapping _tonemapping;
	float _maxExposure;

	/// <param name="dark">0 leaves the camera alone, 1 holds it to its minimum exposure.</param>
	public void Hold( Scene scene, float dark )
	{
		var tonemapping = scene.Camera.IsValid() ? scene.Camera.Components.Get<Tonemapping>() : null;
		if ( _tonemapping != tonemapping )
		{
			Restore();
			if ( tonemapping.IsValid() && dark > 0.001f )
			{
				_tonemapping = tonemapping;
				_maxExposure = tonemapping.MaximumExposure;
			}
		}
		if ( !_tonemapping.IsValid() )
			return;
		if ( dark <= 0.001f )
		{
			Restore();
			return;
		}
		_tonemapping.MaximumExposure = MathX.Lerp( _maxExposure, MathF.Min( _tonemapping.MinimumExposure, _maxExposure ), dark );
	}

	public void Restore()
	{
		if ( _tonemapping.IsValid() )
			_tonemapping.MaximumExposure = _maxExposure;
		_tonemapping = null;
	}
}
