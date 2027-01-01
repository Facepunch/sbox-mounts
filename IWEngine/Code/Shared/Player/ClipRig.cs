namespace IWEngine;

/// <summary>One of a game's animations, whatever its files are like.</summary>
interface IGameClip
{
	string Name { get; }
	bool Looping { get; }
	/// <summary>In seconds.</summary>
	float Duration { get; }
	/// <summary>How fast someone goes who moves like this.</summary>
	float Speed { get; }
	/// <summary>Things that happen on the way, such as steps, in seconds.</summary>
	(string Name, float Time)[] Moments { get; }
	/// <summary>Where the whole body has got to by some time, from where it began.</summary>
	Vec3 WayAt( float seconds );
}

/// <summary>The skeleton that all soldiers of a game share, and the animations that are made for it.</summary>
abstract class ClipRig
{
	/// <summary>What the part of the body is called that shoots and reloads.</summary>
	public const string ArmsMask = "arms";

	public abstract string SkeletonPath { get; }
	public abstract string ClipPath( string clip );
	/// <summary>An animation by its name, or null.</summary>
	public abstract IGameClip Find( string clip );
	/// <summary>List the skeleton and some animations.</summary>
	/// <param name="mask">The bone where the part of the body begins that shoots and reloads, or null.</param>
	public abstract void Register( MountContext context, IEnumerable<string> clips, string mask = null );
	/// <summary>Read some of them ahead of time, on a worker thread.</summary>
	public abstract void Prepare( IEnumerable<IGameClip> which );
}
