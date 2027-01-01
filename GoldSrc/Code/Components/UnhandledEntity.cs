using System;

namespace GoldSrc.Maps;

/// <summary>
/// An entity the mount has no behavior for, kept with its key/values so a game can supply the behavior.
/// </summary>
public sealed class UnhandledEntity : MapEntity
{
	[Property] public string ClassName { get; set; }
	[Property] public Dictionary<string, string> KeyValues { get; set; } = [];

	/// <summary>Called when another entity uses this one, with the activator, the <see cref="UseType"/> and the value.</summary>
	public Action<GameObject, int, float> Used { get; set; }

	public override void Trigger( GameObject activator = null ) => Notify( activator, UseType.Toggle );
	public override void TurnOn( GameObject activator = null ) => Notify( activator, UseType.On );
	public override void TurnOff( GameObject activator = null ) => Notify( activator, UseType.Off );
	public override void SetValue( float value, GameObject activator = null ) => Notify( activator, UseType.Set, value );

	/// <summary>Fire everything this entity's "target" key points at.</summary>
	public void FireTarget( GameObject activator ) => Fire( OnTrigger, activator );

	private void Notify( GameObject activator, UseType use, float value = 0f )
	{
		if ( CanTrigger ) Used?.Invoke( activator, (int)use, value );
	}
}
