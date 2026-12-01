using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>The basement call sets the keypad code before adding the phone note.</summary>
[Hide]
public sealed class BasementCode : MapEntity
{
	const int PhoneCode = 5247;
	internal const string CodeKey = "cof_basement_keypad_code";
	internal const string NoteKey = "cof_basement_phone_note";

	[Property] public bool IsNote { get; set; }

	internal static string ReadNote( MapState map ) => map?.GetGlobal( NoteKey ) == 1
		? $"Phone code: {map.GetGlobal( CodeKey )}"
		: null;

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || !Map.IsValid() ) return;

		if ( !IsNote )
		{
			Map.SetGlobal( CodeKey, PhoneCode );
			return;
		}

		if ( Map.GetGlobal( CodeKey ) != PhoneCode || Map.GetGlobal( NoteKey ) != 0 ) return;
		Map.SetGlobal( NoteKey, 1 );
		var player = activator?.GetComponentInParent<PlayerController>();
		if ( player.IsValid() )
		{
			using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) ShowNote();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowNote()
	{
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = "Phone code added to notes",
			Position = new Vector2( -1, 0.82f ),
			Color = Color.White,
			HoldTime = 3
		} );
	}
}
