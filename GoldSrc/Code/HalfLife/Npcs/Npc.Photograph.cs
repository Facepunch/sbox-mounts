namespace GoldSrc.HalfLife;

public partial class Npc
{
	internal sealed record SavedPhotograph( string Sequence, float Time );

	[Sync( SyncFlags.FromHost )] string PhotographedSequence { get; set; }
	[Sync( SyncFlags.FromHost )] float PhotographedTime { get; set; }

	internal void Photograph()
	{
		if ( !Networking.IsHost || !_loaded || Health <= 0 || Definition.Mount != "cof" || IsScripted ||
			ScriptedIdle is not null || PhotographedSequence is not null ) return;
		var (sequence, time) = DisplayedPose;
		sequence ??= RestSequence;
		if ( sequence is null ) return;
		RestorePhotograph( new( sequence.Name, time ) );
	}

	internal SavedPhotograph CapturePhotograph() => PhotographedSequence is { } sequence ? new( sequence, PhotographedTime ) : null;

	internal void RestorePhotograph( SavedPhotograph saved )
	{
		PhotographedSequence = saved?.Sequence;
		PhotographedTime = saved?.Time ?? 0;
		if ( saved is null ) return;

		Movement?.Stop();
		if ( MapNavigation.IsValid() ) MapNavigation.UpdatePosition = false;
	}

	bool ApplyPhotographedPose()
	{
		if ( Find( PhotographedSequence ) is not { } sequence || !Renderer.Animation.IsValid ) return false;
		var parameters = Renderer.Animation.Parameters;
		if ( !parameters.TryGetFloat( sequence.TimeParameter, out _ ) )
			Renderer.Animation.Graph = _modelLoader.AnimationGraphs.GetGraph( [sequence], _modelLoader.Controllers, ControllerParameters );
		Renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, sequence.Name );
		Renderer.Animation.Parameters.Set( sequence.TimeParameter, PhotographedTime );
		_shownSequence = sequence;
		return true;
	}
}
