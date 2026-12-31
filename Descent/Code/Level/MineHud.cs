namespace Descent;

public partial class GameMount
{
	System.Lazy<string[]> _messages;
	internal string[] MineMessages => _messages?.Value;
	string[] ReadMineMessages()
	{
		var bytes = ReadHogEntry( "descent.txb" );
		if ( bytes == null ) return null;
		var text = MineScorePage.DecodeText( bytes );
		if ( text.Length <= 498 ) return null;
		return [null,text[12]+" "+text[15],text[13]+" "+text[15],text[14]+" "+text[15],text[132],
			text[445],text[12]+" "+text[16],text[13]+" "+text[16],text[14]+" "+text[16],
			text[498],text[193],text[307]];
	}
}

public sealed partial class PyroGX
{
	// HUD.C keeps one empty slot in a four-entry ring. Three bytes carry
	// the visible message IDs, oldest first. Only the host advances time.
	[Sync( SyncFlags.FromHost )] internal int HudMessages { get; private set; }
	int _messageTime;

	internal void MineMessage( int id )
	{
		int queue = HudMessages;
		if ( queue > 65535 ) queue >>= 8;
		int shift = queue == 0 ? 0 : queue <= 255 ? 8 : 16;
		if ( shift == 0 || queue >> (shift - 8) != id ) queue |= id << shift;
		if ( HudMessages != queue ) HudMessages = queue;
		_messageTime = 3 * MineClock.Hz;
	}

	void TickMessages()
	{
		if ( HudMessages == 0 || --_messageTime >= 0 ) return;
		HudMessages >>= 8;
		_messageTime = 2 * MineClock.Hz;
	}
}
