using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class WallKeypad : MapEntity
{
	const float Reach = 128;
	const string PressSound = "keypad/keypad_press.wav";
	const string DeniedSound = "keypad/keypad_deny.wav";
	const string AcceptedSound = "keypad/keypad_activate.wav";

	string SolvedKey => $"cof_keypad_solved:{EntityIndex}";
	internal bool Solved => Map?.GetGlobal( SolvedKey ) == 1;

	internal string CodeNote => BasementCode.ReadNote( Map );

	internal bool CanUse( PlayerController player ) => CanTrigger && Map.IsValid() && !Solved && player.IsValid() &&
		(player.WorldPosition - WorldPosition).LengthSquared <= Reach * Reach && MapState.PlayerVitals( player ) is { Health: > 0 };

	public override void Trigger( GameObject activator = null )
	{
		var player = activator?.GetComponentInParent<PlayerController>();
		if ( player.IsValid() ) RequestPad( player );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	[Rpc.Host]
	void RequestPad( PlayerController player )
	{
		if ( !CanUse( player ) || (Rpc.Caller is not null && Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller) )
			return;
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) OpenPad( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void OpenPad( PlayerController player )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.IsProxy ||
			Scene.GetAllComponents<NumberPad>().Any() ) return;

		var go = new GameObject( false, "Wall keypad" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved;
		go.AddComponent<ScreenPanel>().ZIndex = 200;
		var pad = go.AddComponent<WallKeypadPad>();
		pad.Keypad = this;
		pad.Player = player;
		go.Enabled = true;
	}

	[Rpc.Host]
	internal void Submit( PlayerController player, string number )
	{
		if ( !CanUse( player ) || (Rpc.Caller is not null && (player.Network.Owner ?? Connection.Local) != Rpc.Caller) ||
			number?.Length != 4 || !number.All( char.IsAsciiDigit ) )
			return;

		var code = Map.GetGlobal( BasementCode.CodeKey );
		var accepted = code > 0 && number == code.ToString( "D4", System.Globalization.CultureInfo.InvariantCulture );
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			mount.NpcAudio.Emit( accepted ? AcceptedSound : DeniedSound, WorldPosition );
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) ShowResult( accepted );
		if ( !accepted ) return;

		Map.SetGlobal( SolvedKey, 1 );
		Fire( OnTrigger, player.GameObject );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowResult( bool accepted )
	{
		foreach ( var pad in Scene.GetAllComponents<WallKeypadPad>() )
		{
			if ( pad.Keypad != this ) continue;
			if ( accepted ) pad.GameObject.Destroy();
			else pad.ShowResult( "Incorrect code" );
			break;
		}
	}

	internal void PlayDigit()
	{
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			HalfLife.NpcAudio.Play( mount.NpcAudio.Find( PressSound ), WorldPosition );
	}
}
