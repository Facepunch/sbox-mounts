using System;

namespace Source1;

[Hide]
public sealed class PropAnimation : Component, IMapInput
{
	[Property] public string DefaultSequence { get; set; }
	[Property] public bool HoldAnimation { get; set; }
	[Property] public Doo OnAnimationDone { get; set; }

	bool _started;
	TimeUntil? _finish;

	[Sync( SyncFlags.FromHost ), Change( nameof( ApplyCollision ) )]
	public bool CollisionDisabled { get; set; }

	void ApplyCollision( bool previous, bool disabled )
	{
		foreach ( var collider in GetComponents<Collider>( true ) )
			collider.Enabled = !disabled;
	}

	public void SetCollisionDisabled( bool disabled ) => CollisionDisabled = disabled;

	// Turning a dynamic prop off only hides the model. The map controls
	// collision separately through EnableCollision and DisableCollision.
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( ApplyHidden ) )]
	public bool Hidden { get; set; }

	public void SetHidden( bool hidden ) => Hidden = hidden;

	void ApplyHidden( bool previous, bool hidden )
	{
		if ( GetComponent<ModelRenderer>( true ) is { } renderer ) renderer.Enabled = !hidden;
	}

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )]
	public string Sequence { get; set; }

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( ApplySkin ) )]
	public int Skin { get; set; } = -1;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		if ( input.Equals( "SetDefaultAnimation", StringComparison.OrdinalIgnoreCase ) )
			return this.Call( nameof( SetDefaultAnimation ), new Doo.LiteralExpression { LiteralValue = parameter } );
		var name = input.ToLowerInvariant();
		if ( name is "enable" or "turnon" or "disable" or "turnoff" )
			return this.Call( nameof( SetHidden ), new Doo.LiteralExpression { LiteralValue = name is "disable" or "turnoff" } );
		var disable = input.Equals( "DisableCollision", StringComparison.OrdinalIgnoreCase );
		if ( disable || input.Equals( "EnableCollision", StringComparison.OrdinalIgnoreCase ) )
			return this.Call( nameof( SetCollisionDisabled ), new Doo.LiteralExpression { LiteralValue = disable } );
		if ( input.Equals( "Skin", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( parameter.Length == 0 ) return this.Call( nameof( SetSkinValue ), MapInputs.Parameter( parameter ) );
			if ( int.TryParse( parameter, out var skin ) && skin >= 0 )
				return this.Call( nameof( SetSkin ), new Doo.LiteralExpression { LiteralValue = skin } );
		}
		if ( input.Equals( "SetAnimation", StringComparison.OrdinalIgnoreCase ) && parameter.Length > 0 )
			return this.Call( nameof( SetAnimation ), new Doo.LiteralExpression { LiteralValue = parameter } );
		return null;
	}

	public void SetSkin( int skin ) => Skin = skin;

	public void SetSkinValue( string value )
	{
		if ( int.TryParse( value, out var skin ) && skin >= 0 ) SetSkin( skin );
	}

	void ApplySkin( int previous, int skin )
	{
		if ( skin < 0 ) return;
		var renderer = GetComponent<ModelRenderer>( true );
		var model = renderer?.Model;
		if ( model.IsValid() && skin < model.MaterialGroupCount )
			renderer.MaterialGroup = model.GetMaterialGroupName( skin );
	}

	public void SetDefaultAnimation( string sequence ) => DefaultSequence = sequence;

	public void SetAnimation( string sequence )
	{
		if ( Sequence == sequence ) Restart();
		else Sequence = sequence;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Restart() => Apply( Sequence, Sequence );

	protected override void OnStart()
	{
		_started = true;
		Apply( null, Sequence );
		if ( Hidden ) ApplyHidden( false, true );
		ApplySkin( -1, Skin );
	}

	protected override void OnFixedUpdate()
	{
		if ( _finish is not { } due || due > 0 ) return;
		_finish = null;
		if ( OnAnimationDone is not null ) RunDoo( OnAnimationDone );
		if ( !HoldAnimation && !string.IsNullOrEmpty( DefaultSequence ) && DefaultSequence != Sequence )
			SetAnimation( DefaultSequence );
	}

	void Apply( string previous, string sequence )
	{
		// Generated graphs have no on-disk asset. Serialize the sequence name
		// in scene files and templates, and build the graph on the live prop.
		if ( !_started ) return;
		_finish = null;
		if ( string.IsNullOrEmpty( sequence ) || GetComponent<SkinnedModelRenderer>( true ) is not {} renderer ) return;
		var model = renderer.Model;
		if ( !model.IsValid() ) return;
		var clips = model.AnimationClips();
		var animation = ModelSequences.Of( model ).Get( sequence );
		var graph = clips.SequenceGraph( animation );
		if ( graph is null ) return;
		if ( Networking.IsHost && !animation.Looping && clips.TryGetValue( animation.Name, out var clip ) )
			_finish = clip.Duration;
		if ( previous == sequence ) renderer.Animation.Graph = null;
		renderer.Animation.Graph = graph;
		renderer.UseAnimGraph = true;
	}
}
