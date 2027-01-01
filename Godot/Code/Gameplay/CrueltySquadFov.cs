using System;

namespace CrueltySquad;

/// <summary>
/// The game's fields of view are up and down (Godot's keep_height). A camera's here are along its
/// <see cref="CameraComponent.FovAxis"/>: Sandbox makes the player's camera vertical, others are across.
/// </summary>
static class CrueltySquadFov
{
	static float Aspect => Screen.Height > 0 ? Screen.Width / Screen.Height : 16f / 9f;

	/// <summary>Vertical degrees as the camera's own.</summary>
	public static float FromVertical( CameraComponent camera, float degrees ) =>
		camera.FovAxis == CameraComponent.Axis.Vertical ? degrees : Scale( degrees, Aspect );

	/// <summary>The camera's own degrees as vertical ones.</summary>
	public static float ToVertical( CameraComponent camera, float degrees ) =>
		camera.FovAxis == CameraComponent.Axis.Vertical ? degrees : Scale( degrees, 1 / Aspect );

	static float Scale( float degrees, float by ) => (2 * MathF.Atan( MathF.Tan( degrees.DegreeToRadian() / 2 ) * by )).RadianToDegree();
}
