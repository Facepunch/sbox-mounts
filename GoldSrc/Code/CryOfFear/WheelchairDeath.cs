using System;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class WheelchairDeath : Component, ICameraModifier
{
	const float DeathHold = 2;

	[Property] public Guid Viewer { get; set; }
	[Property] public Transform CameraPose { get; set; }
	[Property] public string Sequence { get; set; }
	[Property] public float Elapsed { get; set; }
	internal MapState Scenario { get; set; }

	SkinnedModelRenderer _renderer;
	StudioSequence _clip;
	TimeSince _age;
	bool _finished;

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer || !WheelchairDrive.TryLoadModel( out _, out var loader ) ) return;
		loader.EnsureNpcAnimations();
		_clip = loader.Sequences.FirstOrDefault( sequence => sequence.Name == Sequence );
		_renderer = GetComponent<SkinnedModelRenderer>();
		if ( !_renderer.IsValid() || _clip is null ) return;

		_renderer.UseAnimGraph = true;
		_renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( [_clip] );
	}

	protected override void OnUpdate()
	{
		if ( _clip is not null && _renderer.IsValid() && _renderer.Animation.IsValid )
		{
			var time = _clip.Name == "reload" ? Math.Min( Elapsed / _clip.Duration, 1 ) : (Elapsed % _clip.Duration) / _clip.Duration;
			_renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, _clip.Name );
			_renderer.Animation.Parameters.Set( _clip.TimeParameter, time );
		}

		if ( !Networking.IsHost || _finished || _age < DeathHold ) return;
		_finished = true;
		if ( Scenario.IsValid() ) Scenario.LoadCheckpoint();
	}

	int ICameraModifier.CameraOrder => 350;
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var local = Connection.Local?.Id ?? Guid.Empty;
		if ( _age >= DeathHold || Viewer != local || camera != Scene.Camera ) return;
		view.Position = CameraPose.Position;
		view.Rotation = CameraPose.Rotation;
	}
}
