using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class GameText : MapEntity
{
	[Property] public TitleMessage Message { get; set; }
	[Property] public int Channel { get; set; }
	[Property] public bool AllPlayers { get; set; }

	internal static GameText Create( Entity entity )
	{
		var text = MapBuilder.CreatePoint( entity ).AddComponent<GameText>();
		text.AllPlayers = (entity.SpawnFlags & 1) != 0;
		text.Channel = entity.GetInt( "channel" ) & 255;
		text.Message = new TitleMessage
		{
			Text = entity.GetString( "message" )?.Replace( "\\n", "\n" ),
			Position = new Vector2( entity.GetFloat( "x" ), entity.GetFloat( "y" ) ),
			Color = Tint( entity.GetVector3( "color" ) ),
			Color2 = Tint( entity.GetVector3( "color2" ) ),
			Effect = entity.GetInt( "effect" ),
			FadeIn = entity.GetFloat( "fadein" ),
			FadeOut = entity.GetFloat( "fadeout" ),
			FxTime = entity.GetFloat( "fxtime" ),
			HoldTime = entity.GetFloat( "holdtime" )
		};
		return text;
	}

	static Color Tint( Vector3 rgb ) => new( rgb.x / 255f, rgb.y / 255f, rgb.z / 255f );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !IsMasterTriggered( activator ) ) return;
		if ( AllPlayers ) Show();
		else if ( activator.IsValid() && activator.GetComponentInParent<PlayerController>() is { } player )
		{
			using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) Show();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show()
	{
		if ( !Application.IsDedicatedServer ) Scene.GetSystem<MessageDisplay>().Show( Message, Channel );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
