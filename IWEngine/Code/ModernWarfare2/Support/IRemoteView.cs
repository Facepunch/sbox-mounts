namespace IWEngine.ModernWarfare2;

/// <summary>What a player does with something that they steer from afar.</summary>
readonly record struct RemoteKeys( Angles Look, bool Fires, bool Pressed, int Step );

/// <summary>Something far away that its owner looks through and steers.</summary>
interface IRemoteView : IValid
{
	Guid Owner { get; }
	string Kind { get; }
	/// <summary>Someone sits in front of the screen.</summary>
	bool IsManned { get; }
	Transform Eye { get; }
	float Fov { get; }
	GameObject GameObject { get; }
	void Steer( in RemoteKeys keys );
	/// <summary>The pictures over the screen, in units of the game's own.</summary>
	string[] Overlays { get; }
	/// <summary>What's ready, for the lower edge.</summary>
	string Status { get; }
	float? Left { get; }
}
