namespace PerfectDark;

internal static class Loading
{
	/// <summary>
	/// Runs a loader's work. Whatever goes wrong is written to the log with the resource's path, and
	/// the resource comes back empty: one bad file should not take anything else with it, and should
	/// say which file it was.
	/// </summary>
	public static T Try<T>( string path, System.Func<T> work ) where T : class
	{
		try
		{
			return work();
		}
		catch ( System.Exception e )
		{
			Log.Warning( $"Perfect Dark: could not load {path}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}
}
