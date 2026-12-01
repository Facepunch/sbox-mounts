using Sandbox.UI;

namespace GoldSrc.CryOfFear;

[Hide]
public abstract class NumberPad : PanelComponent
{
	protected abstract int MaxLength { get; }
	protected abstract string Heading { get; }
	protected abstract string Placeholder { get; }
	protected abstract string SubmitLabel { get; }
	protected virtual string Note => null;
	protected abstract bool CanStayOpen { get; }
	protected abstract void SendNumber( string number );
	protected abstract void PlayDigit( char digit );
	protected virtual void Close() => GameObject.Destroy();
	MouseVisibility _previousMouse;
	TextEntry _number;
	Label _result;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( Panel is null ) return;

		_previousMouse = Mouse.Visibility;
		Mouse.Visibility = MouseVisibility.Visible;
		Panel.Style.Width = Panel.Style.Height = Length.Percent( 100 );
		Panel.Style.AlignItems = Align.Center;
		Panel.Style.JustifyContent = Justify.Center;
		Panel.Style.PointerEvents = PointerEvents.All;
		Panel.Style.BackgroundColor = new Color( 0, 0, 0, 0.55f );

		var keypad = Panel.Add.Panel();
		keypad.Style.Width = 280;
		keypad.Style.Padding = 20;
		keypad.Style.RowGap = 8;
		keypad.Style.FlexDirection = FlexDirection.Column;
		keypad.Style.BackgroundColor = new Color( 0.09f, 0.11f, 0.12f );
		keypad.AddChild( new Label( Heading ) ).Style.FontSize = 22;

		_number = keypad.AddChild<TextEntry>();
		_number.MaxLength = MaxLength;
		_number.Placeholder = Placeholder;
		_number.Style.Height = 38;
		_number.Style.Padding = 8;
		_number.Style.BackgroundColor = new Color( 0.16f, 0.19f, 0.2f );
		_number.AddEventListener( "onsubmit", Submit );
		_number.AddEventListener( "oncancel", Close );
		_number.Focus();

		foreach ( var row in new[] { "123", "456", "789", "0" } )
		{
			var keys = AddRow( keypad );
			foreach ( var digit in row )
				AddKey( keys, digit.ToString(), () => EnterDigit( digit ) );
		}

		var commands = AddRow( keypad );
		AddKey( commands, SubmitLabel, Submit );
		AddKey( commands, "Cancel", Close );
		_result = keypad.AddChild( new Label() );
		if ( Note is { Length: > 0 } note ) keypad.AddChild( new Label( note ) );
	}

	static Panel AddRow( Panel parent )
	{
		var row = parent.Add.Panel();
		row.Style.ColumnGap = 8;
		return row;
	}

	static void AddKey( Panel parent, string text, System.Action action )
	{
		var key = parent.AddChild<Button>();
		key.Text = text;
		key.Style.FlexGrow = 1;
		key.Style.Height = 34;
		key.Style.AlignItems = Align.Center;
		key.Style.JustifyContent = Justify.Center;
		key.Style.BackgroundColor = new Color( 0.19f, 0.22f, 0.24f );
		key.AddEventListener( "onclick", action );
	}

	internal void ShowResult( string text ) => _result.Text = text;

	void EnterDigit( char digit )
	{
		if ( _number.Text.Length >= MaxLength ) return;
		_number.Text += digit;
		_result.Text = "";
		PlayDigit( digit );
	}

	void Submit()
	{
		if ( _number.Text.Length > 0 && _number.Text.All( char.IsAsciiDigit ) )
			SendNumber( _number.Text );
	}

	protected override void OnUpdate()
	{
		if ( !CanStayOpen ) Close();
	}

	protected override void OnDisabled()
	{
		if ( _number is not null && Mouse.Visibility == MouseVisibility.Visible ) Mouse.Visibility = _previousMouse;
		base.OnDisabled();
	}
}
