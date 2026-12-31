using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

/// <summary>A vertical climb measured on the hold mesh, in s&amp;box inches.</summary>
public readonly record struct TankerLadder( float X, float Y, float Bottom, float Top, float Depth = 15, float Width = 30 )
{
	public static IEnumerable<TankerLadder> For( string stage )
	{
		if ( stage == "w04a" )
		{
			// The three rung sets face down the same bulkhead. Stay slightly
			// out from its face at Y=153 and above the landing so a player
			// can step backwards onto the deck before letting go.
			yield return new( 453, 145, -355, -172 );
			yield return new( 414, 145, -669, -329 );
			yield return new( -414, 145, -669, -329 );
		}
	}
}
