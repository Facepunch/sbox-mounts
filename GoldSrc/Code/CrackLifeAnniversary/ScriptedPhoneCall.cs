using GoldSrc.Maps;

namespace GoldSrc.CrackLifeAnniversary;

[Hide]
public sealed class ScriptedPhoneCall : MapEntity
{
	internal static readonly float[] LineDelays = [7, 5, 5, 6, 7, 5, 6];

	[Property] public int FirstLine { get; set; }
	[Property] public int LineCount { get; set; }
	[Property] public TitleMessage RingTitle { get; set; }
	[Property] public TitleMessage[] LineTitles { get; set; } = [];

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var player = activator?.GetComponentInParent<PlayerController>()
			?? Scene.GetAllComponents<PlayerController>().FirstOrDefault();
		if ( !player.IsValid() ) return;

		if ( FirstLine == 0 && LineCount == 0 )
			player.GetComponent<IncomingPhoneCall>()?.Cancel();
		else
			player.GameObject.GetOrAddComponent<IncomingPhoneCall>().Ring( this, player );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	internal void Answer( GameObject activator ) => Fire( OnTrigger, activator );

	internal void ShowTitle( PlayerController player, int line )
	{
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) ShowTitle( line );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowTitle( int line )
	{
		var title = line < 0 ? RingTitle : LineTitles.ElementAtOrDefault( line );
		Scene.GetSystem<MessageDisplay>()?.Show( title );
	}
}

[Hide]
public sealed class IncomingPhoneCall : Component
{
	ScriptedPhoneCall _source;
	PlayerController _player;
	TimeUntil _nextRing, _repeatTitle;

	internal void Ring( ScriptedPhoneCall source, PlayerController player )
	{
		_source = source;
		_player = player;
		_repeatTitle = 6;
		RingPhone();
		_source.ShowTitle( _player, -1 );
	}

	internal void Cancel() => _source = null;

	internal ScriptedPhoneCall Take()
	{
		var source = _source;
		Cancel();
		return source;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !_source.IsValid() || !_player.IsValid() || _nextRing > 0 ) return;
		RingPhone();
		if ( _repeatTitle <= 0 ) _source.ShowTitle( _player, -1 );
	}

	void RingPhone()
	{
		if ( Sandbox.Mounting.Directory.Get( "clanniversary" ) is GameMount mount )
			mount.NpcAudio.Emit( "player/phone.wav", _player.WorldPosition );
		_nextRing = 3;
	}
}
