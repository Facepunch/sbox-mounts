namespace ModernWarfareTwo;

/// <summary>A copy of a soldier or a grenade, which only does in a replay what the real one did.</summary>
[Hide]
public sealed class ReplayGhost : Component
{
	SkinnedModelRenderer _body;
	ModelRenderer _gun;
	SoldierFigure _figure;
	GunKind _kind;
	bool _ready, _seen, _fell, _isSelf;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal bool IsSeen => _seen;

	/// <param name="look">Which soldier it is, or null.</param>
	/// <param name="model">What it looks like if it isn't one.</param>
	internal static ReplayGhost Create( Scene scene, string look, string model )
	{
		var thing = scene.CreateObject( true );
		thing.Name = "Replay";
		thing.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var ghost = thing.AddComponent<ReplayGhost>();
		var body = new GameObject( thing, true, "Body" );
		ghost._body = body.AddComponent<SkinnedModelRenderer>( false );
		if ( look is not null && Mount?.Soldiers.FirstOrDefault( x => x.Id == look ) is { } who )
		{
			ghost._body.UseAnimGraph = true;
			ghost._figure = new( ghost._body );
			ghost._gun = new GameObject( thing, true, "Gun" ).AddComponent<ModelRenderer>( false );
			model = who.ModelPath;
		}
		if ( model is not null ) _ = ghost.Dress( model );
		return ghost;
	}

	async Task Dress( string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !this.IsValid() || !_body.IsValid() || !model.IsValid() || model.IsError ) return;
		_body.Model = model;
		_ready = true;
	}

	internal void Hide() => See( false );

	void See( bool seen )
	{
		_seen = seen;
		if ( _body.IsValid() ) _body.Enabled = seen && _ready;
		if ( !_gun.IsValid() ) return;
		_gun.Enabled = seen && !_fell && _kind is not null && _gun.Model.IsValid();
		// Nobody sees himself, only his shadow
		_body.RenderType = _gun.RenderType = _isSelf && !_fell ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
	}

	internal void Place( Vector3 at, Rotation turn )
	{
		WorldTransform = new Transform( at, turn );
		See( true );
	}

	/// <param name="self">The replay looks through the eyes of this one.</param>
	internal void Act( Vector3 at, in FigureState state, GunKind gun, bool self )
	{
		_isSelf = self;
		WorldTransform = new Transform( at, Rotation.FromYaw( state.Yaw ) );
		if ( gun != _kind )
		{
			_kind = gun;
			_ = Arm( gun );
		}
		See( true );
		if ( !_ready || _figure is null ) return;
		_figure.Take( gun );
		_figure.Update( state );
	}

	async Task Arm( GunKind gun )
	{
		var model = gun is null ? null : await gun.LoadWorldAsync();
		if ( this.IsValid() && _gun.IsValid() && _kind == gun ) _gun.Model = model;
	}

	/// <param name="clip">The animation he died with, or null for any that fits.</param>
	internal void Fall( Vector3 at, float yaw, string clip )
	{
		if ( _fell || _figure is null )
		{
			See( true );
			return;
		}
		_fell = true;
		See( true );
		FallenSoldier.Copy( GameObject, _body, _figure, at, yaw, clip );
	}

	Transform? Muzzle => this.IsValid() && _seen && _kind is { } kind && _figure?.Hand is { } hand ? hand.ToWorld( kind.WorldMuzzle ).WithScale( 1 ) : null;

	internal void Shoot( bool flashes )
	{
		if ( !_seen || _fell ) return;
		_figure?.Shoot();
		if ( flashes && _kind is { IsGrenade: false } kind ) EffectSystem.PlayOn( Scene, kind.Weapon.WorldFlash, () => Muzzle );
	}

	internal void Strike()
	{
		if ( _seen && !_fell ) _figure?.Strike();
	}

	protected override void OnPreRender()
	{
		if ( _gun.IsValid() && _figure?.Hand is { } hand ) _gun.WorldTransform = hand;
	}
}
