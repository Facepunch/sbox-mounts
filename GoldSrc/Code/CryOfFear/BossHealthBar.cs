using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>
/// cof_bosshealthbar assigns a named actor's health to the activating player's HUD.
/// </summary>
[Hide]
public sealed class BossHealthBar : MapEntity
{
	const float ShowForEveryone = 666;

	[Property] public string ActorName { get; set; }
	[Property] public string EmptyTexture { get; set; }
	[Property] public string FullTexture { get; set; }

	public override void Trigger( GameObject activator = null ) => SetValue( 0, activator );
	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void SetValue( float value, GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !Map.IsValid() || EmptyTexture is null || FullTexture is null ) return;
		var player = activator?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Map.Find( ActorName ) is not Monster actor ) return;

		var display = Scene.GetSystem<BossHealthDisplay>();
		if ( Networking.IsActive && value == ShowForEveryone )
		{
			foreach ( var viewer in Scene.GetAllComponents<PlayerController>() )
				display?.Track( this, actor, viewer );
		}
		else display?.Track( this, actor, player );
	}

	internal void Publish( PlayerController player, int health, int maximum )
	{
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) Receive( player, health, maximum );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Receive( PlayerController player, int health, int maximum )
	{
		if ( !Application.IsDedicatedServer && player.IsValid() && !player.IsProxy )
			Scene.GetSystem<BossHealthDisplay>()?.Show( this, player, health, maximum );
	}
}
