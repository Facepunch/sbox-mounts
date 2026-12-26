namespace UnrealEngine4;

/// <summary>
/// Matches Unreal's crouched eye height (CrouchedEyeHeight 45 cm above the feet). sbox's default leaves the eye
/// 28 units (71 cm) above the feet, too high to go under the water surface in the game's shallow pools.
/// </summary>
public sealed class TowerUnitePlayerTuning : Component
{
	const float DuckedEyeDistanceFromTop = 18f;

	PlayerController? _player;

	protected override void OnUpdate()
	{
		if ( _player is { IsValid: true } )
		{
			if ( _player.DuckedEyeDistanceFromTop != DuckedEyeDistanceFromTop )
				_player.DuckedEyeDistanceFromTop = DuckedEyeDistanceFromTop;
			return;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			_player = player;
			_player.DuckedEyeDistanceFromTop = DuckedEyeDistanceFromTop;
			return;
		}
	}
}
