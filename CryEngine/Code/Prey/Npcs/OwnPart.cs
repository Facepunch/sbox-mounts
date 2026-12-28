using Sandbox;

namespace Prey;

/// <summary>What every machine adds to someone for itself, such as their voice. It isn't sent to others, nor saved with them.</summary>
internal static class OwnPart
{
	public static T AddTo<T>( GameObject on ) where T : Component, new()
	{
		var part = on.AddComponent<T>( false );
		part.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		part.Enabled = true;
		return part;
	}
}
