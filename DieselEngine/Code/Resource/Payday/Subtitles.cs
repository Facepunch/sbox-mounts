namespace Diesel;

/// <summary>PAYDAY marker labels are localization IDs; ordinary sound markers are not captions.</summary>
static class PaydaySubtitles
{
	public static SubtitleTrack Create( IEnumerable<WwiseBank.Cue> cues, IReadOnlyDictionary<ulong, string> strings )
	{
		var words = new List<SubtitleTrack.Word>();
		foreach ( var cue in cues )
		{
			if ( !float.IsFinite( cue.Start ) || !float.IsFinite( cue.End ) || cue.Start < 0 || cue.End <= cue.Start
				|| string.IsNullOrWhiteSpace( cue.Label ) || !strings.TryGetValue( IdString.Hash( cue.Label ), out var text )
				|| string.IsNullOrWhiteSpace( text ) ) continue;
			// Markers time whole lines; native text timing supplies word timings.
			var track = SubtitleTrack.FromText( text.Replace( "$NL;", "\n" ), cue.End - cue.Start );
			words.AddRange( track.Words.Select( word => new SubtitleTrack.Word
			{
				Text = word.Text, StartTime = word.StartTime + cue.Start, EndTime = word.EndTime + cue.Start
			} ) );
		}
		return words.Count == 0 ? null : new SubtitleTrack( words );
	}
}
