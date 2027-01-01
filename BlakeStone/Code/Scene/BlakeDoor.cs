using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed class BlakeDoor : BlakeUse
{
	[Property] public BlakeDoor Linked { get; set; }
	[Property] public int X { get; set; }
	[Property] public int Y { get; set; }
	[Property] public int Code { get; set; }
	[Property] public int SpriteStart { get; set; }
	[Property] public string Key { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Unlocked { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Fraction { get; private set; }

	internal readonly record struct Snapshot( int State, float Elapsed, float Initial, bool Unlocked );
	internal Snapshot Save() => new( (int)action, Time.Now - start, initial, Unlocked );
	internal void Restore( Snapshot row )
	{
		action = (Action)row.State;
		start = Time.Now - row.Elapsed;
		initial = row.Initial;
		Unlocked = row.Unlocked;
		Fraction = Position;
		if ( box.IsValid() ) box.Enabled = !Open;
	}

	enum Action { Closed, Opening, Open, Closing }
	Action action;
	internal bool Open => action == Action.Open;
	float start, initial, applied = -1;
	bool following;
	int page = -1;
	ModelRenderer panel;
	BoxCollider box;
	Door Info => new( X, Y, Code, Key, null, null, 0 );
	internal bool Locked => CurrentLock != null;
	string CurrentLock => Unlocked || string.IsNullOrEmpty( Key ) ? null : Key;

	protected override void OnStart()
	{
		panel = GetComponent<ModelRenderer>( true );
		box = GetComponent<BoxCollider>( true );
		if ( Networking.IsHost ) box.Enabled = !Open;
		Apply();
	}

	static int Cell( float v ) => (int)MathF.Floor( v / Tile );

	protected override void Operate( PlayerController player )
	{
		var p = player.WorldPosition - World.WorldPosition;
		int card = Supplies.Card( CurrentLock );
		var result = Info.Access( Cell( p.x ), Cell( p.y ), action == Action.Closed, CurrentLock, (World.Cards & card) != 0 );
		if ( result.Allowed && card != 0 )
		{
			World.Spend( card );
			Unlocked = true;
		}
		if ( !result.Allowed && result.Text != null ) World.PlayCue( 64 + 6, player.WorldPosition );
		World.Display( player, result.Text );
		if ( result.Allowed ) Change( action is Action.Closed or Action.Closing );
	}

	bool Occupied( bool insideOnly )
	{
		const float margin = Tile * 0x5800 / 65536;
		float x = Tile / 2 + (!insideOnly && Info.Vertical ? margin : 0);
		float y = Tile / 2 + (!insideOnly && !Info.Vertical ? margin : 0);
		foreach ( var actor in World.Actors )
		{
			if ( !actor.IsValid() || actor.Health <= 0 ) continue;
			var p = actor.WorldPosition - WorldPosition;
			if ( p.x >= -x && p.x < x && p.y >= -y && p.y < y &&
				p.z < Height && p.z + Height * actor.Def.HeightScale > 0 ) return true;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			var p = player.WorldPosition - WorldPosition;
			if ( p.x < -x || p.x >= x || p.y < -y || p.y >= y ) continue;
			var bounds = player.GameObject.GetBounds();
			if ( bounds.Maxs.z > WorldPosition.z && bounds.Mins.z < WorldPosition.z + Height ) return true;
		}
		return false;
	}

	float Position => action switch
	{
		Action.Closed => 0,
		Action.Open => 1,
		_ => Math.Clamp( initial + (Time.Now - start) / (float)Door.SlideSeconds * (action == Action.Closing ? -1 : 1), 0, 1 )
	};

	internal bool ActorOpen()
	{
		if ( CurrentLock != null ) return false;
		if ( action != Action.Opening ) Change( true );
		return true;
	}

	internal void UnlockAndOpen()
	{
		Unlocked = true;
		Change( true );
	}

	void Change( bool opening )
	{
		if ( !opening && (action != Action.Open || Occupied( false )) ) return;
		if ( opening && action == Action.Open ) start = Time.Now;
		else if ( !opening || action != Action.Opening )
		{
			if ( action == Action.Closed ) World.TransformAreas( X, Y, 1 );
			if ( !opening || action == Action.Closed )
				World.PlayCue( (Info.HighTech ? 5 : 3) + (opening ? 0 : 1), WorldPosition );
			initial = Position;
			start = Time.Now;
			action = opening ? Action.Opening : Action.Closing;
			box.Enabled = true;
		}
		if ( !Linked.IsValid() || Linked.following || Linked == this ) return;
		following = true;
		try { Linked.Unlocked = true; Linked.Change( opening ); }
		finally { following = false; }
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || action == Action.Closed ) return;
		if ( action == Action.Open )
		{
			if ( Time.Now - start >= 300d / 70 ) Change( false );
			return;
		}
		if ( action == Action.Closing && Occupied( true ) ) Change( true );
		Fraction = Position;
		if ( action == Action.Opening && Fraction == 1 )
		{
			action = Action.Open;
			start = Time.Now;
			box.Enabled = false;
		}
		else if ( action == Action.Closing && Fraction == 0 )
		{
			action = Action.Closed;
			World.TransformAreas( X, Y, -1 );
		}
	}

	protected override void OnUpdate() => Apply();

	void Apply()
	{
		if ( applied != Fraction )
		{
			applied = Fraction;
			if ( !Networking.IsHost ) box.Enabled = Fraction < 1;
			panel.Enabled = Fraction < 1;
			if ( panel.Enabled && panel.SceneObject.IsValid() )
				panel.SceneObject.Attributes.Set( "DoorSlide", Fraction );
		}
		if ( Application.IsHeadless || !panel.Enabled ) return;
		var viewer = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition - World.WorldPosition : default;
		int next = Info.Texture( SpriteStart, Cell( viewer.x ), Cell( viewer.y ), CurrentLock != null );
		if ( page == next ) return;
		panel.MaterialOverride = BlakeScene.Page( next );
		page = next;
	}
}
