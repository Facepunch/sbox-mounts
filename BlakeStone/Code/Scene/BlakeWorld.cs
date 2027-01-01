using Sandbox;
using System;
using System.Linq;
using System.Collections.Generic;

namespace BlakeStone;

public sealed partial class BlakeWorld : Component, Component.INetworkListener
{
	[Property] public bool Portable { get; set; }
	internal static BlakeWorld ForInventory( Component source )
	{
		var world = source.Scene.GetAllComponents<BlakeWorld>().FirstOrDefault();
		if ( world.IsValid() || !Networking.IsHost ) return world;
		var root = new GameObject( false, "Blake Stone inventory" );
		world = root.AddComponent<BlakeWorld>();
		world.Portable = true;
		world.MapSlot = 1;
		world.Skill = Math.Clamp( Difficulty, 0, 3 );
		root.Enabled = true;
		root.NetworkSpawn( true, null );
		return world;
	}

	readonly Dictionary<Connection, Supplies> players = [];
	readonly InfoArea info = new();
	Texture texture;
	byte[] pixels;

	void Component.INetworkListener.OnDisconnected( Connection channel )
	{
		viewing.Remove( channel );
		campaign?.Arrivals.Remove( channel.Id );
		players.Remove( channel );
		joined.Remove( channel );
	}

	internal Supplies Inventory( Connection owner )
	{
		if ( !players.TryGetValue( owner, out var kit ) ) players[owner] = kit = new Supplies { Charge = Portable ? 0 : 8 };
		return kit;
	}

	internal void Display( PlayerController player, string text, int priority = MessageGate.General, double duration = MessageGate.Standard )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;
		var recipient = player.Network.Owner ?? Connection.Local;
		if ( recipient == null ) return;
		if ( !Inventory( recipient ).Messages.Accept( text, priority, duration, Time.Now ) ) return;
		using ( Rpc.FilterInclude( recipient ) ) Receive( text, (float)duration );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Receive( string text, float duration )
	{
		if ( Application.IsHeadless ) return;
		var mount = Sandbox.Mounting.Directory.Get( "bstone" ) as BlakeStoneMount;
		if ( mount?.Font == null || mount.Pictures == null ) return;
		messageSerial++;
		info.Receive( text, duration, Time.Now, mount.Font );
		pixels ??= new byte[109 * 37 * 4];
		info.Draw( mount.Font, mount.Pictures, pixels );
		if ( texture == null ) texture = Texture.Create( 109, 37 ).WithData( pixels ).Finish();
		else texture.Update( pixels );
	}

	protected override void OnUpdate()
	{
		if ( hurtPlayer != null && !hurtPlayer.IsValid() ) hurtPlayer = null;
		StepShots();
		if ( !Portable )
		{
			ServiceUse();
			StepBarriers();
			ServiceLights();
			ServiceEnvironment();
			ServiceMusic();
		}
		if ( texture != null && !info.Visible( Time.Now ) ) Clear();
		if ( !Application.IsHeadless && Scene.Camera.IsValid() ) DrawCompanion();
	}

	void Clear()
	{
		texture?.Dispose();
		texture = null;
	}

	protected override void OnDestroy()
	{
		StopHearing();
		Clear();
		if ( heldBody.IsValid() ) heldBody.MotionEnabled = true;
		heldBody = null;
		status?.Dispose();
		companion?.Dispose();
		ReleaseShots();
		foreach ( var shot in projectiles ) shot.RemoveGrip();
		projectiles.Clear();
		flight.Clear();
		joined.Clear();
		players.Clear();
		Foreign.Clear();
		Search = null;
		sprites.Clear();
	}
}
