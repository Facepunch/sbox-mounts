using System;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// A neuromod full of what Typhon are made of. Whoever holds it picks which of them to be, puts it to their eye, and is that a
/// moment later. There's only the one use in it.
/// </summary>
[Title( "Prey Neuromod" ), Category( "Prey" ), Icon( "psychology" ), Hide]
public sealed class PreyNeuromod : PreyWeapon
{
	enum Stage { Ready, Choosing, Installing, Spent }
	Stage stage;
	TyphonKind wanted;
	TimeUntil installed;
	NeuromodMenu menu;

	/// <summary>It has been used. Host only.</summary>
	bool used;

	/// <summary>In a fist around the handle, with what one looks into towards whoever holds it.</summary>
	private protected override Transform InHand => new( new Vector3( 0, 0, -2.9f ), Rotation.FromYaw( 180 ) );

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
	protected override bool WantsReload() => false;
	public override void PrimaryAttack() { }

	/// <summary>One who's sitting somewhere, or is a Typhon already, has to get out of that first.</summary>
	static bool CanChange( PlayerController player ) => player.IsValid() && player.GetComponentInParent<BaseChair>() is null && !TyphonChange.IsChanging( player );

	protected override void OnEquipped()
	{
		base.OnEquipped();
		// So that they're there by the time that it's used
		if ( Mine && PreyGameMount.Current is { } host )
			_ = NeuromodPictures.Load( host );
	}

	protected override void Think()
	{
		if ( stage == Stage.Ready && NextPrimaryFire <= 0 && Input.Pressed( "attack1" ) && Holder is PlayerController player && CanChange( player ) )
			Choose();
		else if ( stage == Stage.Installing && installed )
		{
			stage = Stage.Spent;
			Become( wanted.Id );
		}
	}

	void Choose()
	{
		stage = Stage.Choosing;
		Hear( "Play_UI_Inventory_Menu_In" );
		menu = NeuromodMenu.Open( Scene, Install, Close, () => Hear( "Play_UI_INventory_Menu_Nav" ) );
	}

	/// <summary>Has thought better of it.</summary>
	void Close()
	{
		if ( stage != Stage.Choosing )
			return;
		stage = Stage.Ready;
		SetNextPrimaryFire( 0.3f );
		Hear( "Play_UI_Inventory_Menu_Out" );
		PutAway();
	}

	void PutAway()
	{
		menu?.Close();
		menu = null;
	}

	internal void Install( TyphonKind kind )
	{
		if ( stage != Stage.Choosing || kind is null )
			return;
		PutAway();
		(wanted, stage) = (kind, Stage.Installing);
		installed = LengthOf( "install", 2.5f ) - 0.08f;
		Hear( "Play_UI_Inventory_Stacks_Confirm" );
		Act();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Act()
	{
		if ( !Application.IsDedicatedServer )
			Show( "install", 0.35f, 1, true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Become( string id )
	{
		if ( used || Holder is not PlayerController player || !CanChange( player ) || NeuromodMenu.Offered.FirstOrDefault( x => x.Id == id ) is not { } kind )
			return;
		used = true;
		TyphonChange.Begin( player, kind );
		// There's nothing left in it
		if ( Inventory is { } inventory )
			inventory.Remove( this );
		if ( IsValid )
			DestroyGameObject();
		// Whatever is next in line isn't taken out now
		player.GetComponent<BaseInventoryComponent>()?.ForceHolster();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( stage != Stage.Choosing )
			return;
		// The menu looks for that as well, as either may be the first to come by it
		bool leaves = Mine && Input.EscapePressed;
		if ( leaves )
			Input.EscapePressed = false;
		if ( leaves || !Mine || !menu.IsValid() )
			Close();
	}

	protected override void OnHolstered()
	{
		Close();
		// It has to be begun all over, unless it's in already
		if ( stage == Stage.Installing )
			stage = Stage.Ready;
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		PutAway();
		base.OnDisabled();
	}

	private protected override void Sight( Painter painter, Vector2 center )
	{
		if ( stage == Stage.Ready )
			base.Sight( painter, center );
	}
}
