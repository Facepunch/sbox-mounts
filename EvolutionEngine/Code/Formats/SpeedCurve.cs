using System;

namespace EvolutionEngine.Formats;

/// <summary>How the volume or pitch of a sound follows the speed of what makes it.</summary>
/// <param name="points">In order of speed, in metres per second.</param>
internal sealed class SpeedCurve( (float Speed, float Value)[] points )
{
	/// <summary>Reads the curves that a sound has. Either can be null.</summary>
	/// <param name="container">The path of the list of curves.</param>
	public static (SpeedCurve Gain, SpeedCurve Pitch) Read( PackagesBin packages, string container )
	{
		SpeedCurve gain = null, pitch = null;
		if ( !packages.Contains( container ) ) return default;
		foreach ( var entry in PropertyNode.Parse( packages.ReadText( container ) )["InstanceRtpcs"]?.Children ?? [] )
		{
			var path = PackagesBin.ResolvePath( PackagesBin.FolderOf( container ), entry.Value );
			if ( !packages.Contains( path ) ) continue;
			var properties = PropertyNode.Parse( packages.ReadText( path ) );
			if ( properties["GameParam"]?.Value != "Speed" ) continue;
			var points = properties["Points"]?.Children.Select( x => x["coord"]?.Range ).Where( x => x is not null ).Select( x => (x.Value.Min, x.Value.Max) ).OrderBy( x => x.Item1 ).ToArray();
			if ( points is not { Length: > 0 } ) continue;
			// Curves are for the volume, unless they say otherwise.
			switch ( properties["ControlParam"]?.Value )
			{
				case null: gain = new( points ); break;
				case "CP_PITCH": pitch = new( points ); break;
			}
		}
		return (gain, pitch);
	}

	public float At( float speed )
	{
		int next = Array.FindIndex( points, x => x.Speed >= speed );
		if ( next < 0 ) return points[^1].Value;
		return next == 0 ? points[0].Value : MathX.Remap( speed, points[next - 1].Speed, points[next].Speed, points[next - 1].Value, points[next].Value );
	}
}
