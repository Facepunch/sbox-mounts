namespace DXDecompiler;

/// <summary>
/// Debug-only checks from the upstream library are intentionally no-ops in the
/// s&box package sandbox. Invalid containers are still rejected by its parsers.
/// </summary>
internal static class Debug
{
	public static void Assert( bool condition ) { }
	public static void Assert( bool condition, string message ) { }
	public static void WriteLine( string message ) { }
}
