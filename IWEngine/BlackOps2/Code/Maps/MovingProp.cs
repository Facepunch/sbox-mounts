using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A thing on a map that moves: it swings in the wind, runs all the time, or only does something once.</summary>
/// <param name="Cue">What it waits for, or null.</param>
sealed record PropPlan( string Name, Transform At, ZoneBone[] Bones, ModelPiece[] Pieces, Transform[][] Frames, float Rate, string Cue, float Wait );

[Hide]
public sealed class MovingProp : Component
{
	internal const string Clip = "move";
	/// <summary>Scripts have this for the power.</summary>
	const string PowerCue = "power_on";

	internal SkinnedModelRenderer Renderer { get; set; }
	internal PropPlan Plan { get; set; }

	bool _runs, _checked;
	float _time;

	bool IsCued => Plan.Cue is null || ZombiesMode.Current is { } mode && (Plan.Cue == PowerCue ? mode.HasMainPower : mode.IsOpen( Plan.Cue ));

	protected override void OnUpdate()
	{
		if ( Plan is null || !Renderer.IsValid() ) return;
		bool runs = IsCued;
		// Whoever comes later only sees how it ended
		if ( runs != _runs ) _time = runs && !_checked && Plan.Cue is not null ? float.MaxValue : -Plan.Wait;
		(_runs, _checked) = (runs, true);
		if ( _runs ) _time += Time.Delta;
		float length = (Plan.Frames.Length - 1) / Plan.Rate;
		if ( length <= 0 ) return;
		float share = !_runs || _time <= 0 ? 0 : Plan.Cue is null || Plan.Cue == PowerCue ? _time % length / length : MathF.Min( _time / length, 0.9999f );
		if ( Renderer.Sequence.Name != Clip )
		{
			Renderer.UseAnimGraph = false;
			Renderer.Sequence.Name = Clip;
			Renderer.Sequence.Looping = false;
			Renderer.PlaybackRate = 0;
		}
		Renderer.Sequence.TimeNormalized = share;
	}
}
