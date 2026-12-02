using System;

namespace Source1.Tf2;

[Hide]
public sealed class TankTrack : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	Character _tank;
	Model _model;

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() ) return;
		if ( _model != Renderer.Model )
		{
			_model = Renderer.Model;
			Renderer.Animation.Graph = ModelClips.Of( _model ).SequenceGraph( ModelSequences.Of( _model ).Get( "forward" ) );
			Renderer.UseAnimGraph = true;
		}
		_tank ??= GetComponentInParent<Character>();
		Renderer.PlaybackRate = Math.Clamp( (_tank?.Animation?.MoveVelocity.Length ?? 0) / 80, 0, 1 );
	}
}
