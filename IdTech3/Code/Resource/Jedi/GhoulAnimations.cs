namespace IdTech3.jedi;
/// <summary>Every source animation plus the established convenience aliases.</summary>
public static class GhoulAnimations
{
	public sealed record Sequence( string Name, GlaSkeleton.Clip Clip, bool Alias );
	private static readonly (string Source, string Alias)[] Aliases = [("both_stand1", "idle"), ("both_walk1", "walk"), ("both_run1", "run"), ("both_jump1", "jump"), ("both_death1", "death"), ("both_crouch1idle", "crouch")];
	public static Sequence[] Select( IEnumerable<GlaSkeleton.Clip> clips )
	{
		var result = new List<Sequence>();
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			"bind_pose"
		};
		var sources = new Dictionary<string, GlaSkeleton.Clip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in clips )
		{
			if ( !names.Add( clip.Name ) )
				continue;
			sources.Add( clip.Name, clip );
			result.Add( new Sequence( clip.Name, clip, false ) );
		}

		foreach ( var (source, alias) in Aliases )
			if ( sources.TryGetValue( source, out var clip ) && names.Add( alias ) )
				result.Add( new Sequence( alias, clip, true ) );
		return result.ToArray();
	}

	public static int SourceFrame( GlaSkeleton.Clip clip, int frame )
	{
		if ( (uint)frame >= clip.Count )
			throw new ArgumentOutOfRangeException( nameof( frame ) );
		return clip.Start + (clip.Fps < 0 ? clip.Count - 1 - frame : frame);
	}
}
