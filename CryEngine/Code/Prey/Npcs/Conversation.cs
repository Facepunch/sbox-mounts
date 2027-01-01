using System.Collections.Generic;
using Sandbox;

namespace Prey;

/// <summary>Has those who are near each other speak one at a time. Host only, other than for how loud it is.</summary>
internal static class Conversation
{
	/// <summary>How loud words get. The game turns them down on their way out, to about this.</summary>
	public const float Loudest = 0.07f;

	/// <summary>How near another has to be to wait for it to finish.</summary>
	const float Near = 18 * Space.Metre;

	static readonly Dictionary<Component, RealTimeUntil> speaking = new();
	static readonly List<Component> over = new();

	/// <summary>Whether another one near it is saying something.</summary>
	public static bool Busy( Component who )
	{
		over.Clear();
		bool busy = false;
		foreach ( var (other, until) in speaking )
		{
			if ( until || !other.IsValid() )
				over.Add( other );
			else if ( other != who && other.Scene == who.Scene && other.WorldPosition.Distance( who.WorldPosition ) < Near )
				busy = true;
		}
		foreach ( var other in over )
			speaking.Remove( other );
		return busy;
	}

	/// <summary>It says something that takes so many seconds. The time until which it had better say nothing else.</summary>
	public static float Begin( Component who, float length )
	{
		speaking[who] = length + 0.7f;
		return Time.Now + length + Game.Random.Float( 1.5f, 3 );
	}
}
