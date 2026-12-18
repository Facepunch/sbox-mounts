using System;

namespace Source1;

/// <summary>
/// Replays Titanfall 2's <c>script_rotator</c> / <c>rotate_forever_speed</c> continuous rotation
/// for linked dynamic props. All state needed to run after scene load is serialized via <see cref="PropertyAttribute"/>.
/// </summary>
[Hide]
public sealed class RespawnRotator : Component, Component.DontExecuteOnServer
{
	[Property, Hide] public Vector3 Pivot { get; set; }
	[Property, Hide] public Vector3 Axis { get; set; } = Vector3.Up;
	[Property, Hide] public float DegreesPerSecond { get; set; }
	[Property, Hide] public float StartDelay { get; set; }

	private Transform _initialTransform;
	private float _elapsed;
	private float _angle;
	private bool _captured;

	internal RespawnRotator Configure( Vector3 pivot, Vector3 axis, float degreesPerSecond, float startDelay )
	{
		Pivot = pivot;
		Axis = axis.LengthSquared > float.Epsilon ? axis.Normal : Vector3.Up;
		DegreesPerSecond = degreesPerSecond;
		StartDelay = MathF.Max( 0f, startDelay );
		return this;
	}

	protected override void OnStart()
	{
		_initialTransform = GameObject.WorldTransform;
		_captured = true;
	}

	protected override void OnUpdate()
	{
		if ( !_captured )
		{
			_initialTransform = GameObject.WorldTransform;
			_captured = true;
		}

		_elapsed += Time.Delta;
		if ( _elapsed < StartDelay || MathF.Abs( DegreesPerSecond ) <= 0.001f )
			return;

		var axis = Axis.LengthSquared > float.Epsilon ? Axis.Normal : Vector3.Up;
		_angle = MathF.IEEERemainder( _angle + DegreesPerSecond * Time.Delta, 360f );
		GameObject.WorldTransform = _initialTransform.RotateAround( Pivot, Rotation.FromAxis( axis, _angle ) );
	}
}
