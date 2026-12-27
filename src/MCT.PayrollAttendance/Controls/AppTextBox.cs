using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Controls;

public enum InputLeadingIcon
{
    None,
    Email,
    Lock
}

/// <summary>
/// Input control supporting labeled/unlabeled modes, leading icons, password eye toggle, Focus (#00A4FF), and Error (#CB4154) states.
/// </summary>
public class AppTextBox : UserControl
{
    private readonly Label _lblTitle;
    private readonly TextBox _innerTextBox;
    private readonly Label _lblError;
    private readonly Panel _eyeToggle;

    private string _errorMessage = string.Empty;
    private bool _isFocused;
    private bool _selectAllOnMouseUp;
    private bool _isSanitizing;
    private bool _showLabel = true;
    private bool _showPasswordToggle;
    private int _cornerRadius = AppTheme.Radii.Input;
    private int _boxHeight = 40;
    private InputLeadingIcon _leadingIcon = InputLeadingIcon.None;
    private Color _boxFillColor = AppTheme.Colors.SurfaceWhite;
    private Color _defaultBorderColor = AppTheme.Colors.BorderInput;
    private AppInputMode _inputMode = AppInputMode.Text;
    private int _decimalPlaces = 2;
    private bool _selectAllOnFocus = true;
    private bool _restoreDefaultOnBlur;
    private string _defaultValue = string.Empty;
    private bool _isRequired;
    private decimal? _minValue;
    private decimal? _maxValue;
    private bool _validateOnBlur = true;
    private Func<string, string?>? _customValidator;

    public AppTextBox()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        Size = new Size(320, 76);

        _lblTitle = new Label
        {
            AutoSize = true,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Location = new Point(0, 0),
            Text = "Enter New Password"
        };

        _innerTextBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextDark,
            BackColor = _boxFillColor,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
        };

        _eyeToggle = new Panel
        {
            Size = new Size(32, 32),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
            Visible = false
        };
        _eyeToggle.Paint += EyeToggle_Paint;
        _eyeToggle.Click += (_, _) =>
        {
            UseSystemPasswordChar = !UseSystemPasswordChar;
            _eyeToggle.Invalidate();
        };

        _lblError = new Label
        {
            AutoSize = true,
            Font = AppTheme.Typography.Validation(),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Visible = false
        };

        _innerTextBox.Enter += (_, _) =>
        {
            _isFocused = true;
            if (_selectAllOnFocus && !string.IsNullOrEmpty(_innerTextBox.Text))
            {
                _selectAllOnMouseUp = true;
                _innerTextBox.SelectAll();
            }
            Invalidate();
        };
        _innerTextBox.MouseUp += (_, _) =>
        {
            if (_selectAllOnMouseUp)
            {
                _selectAllOnMouseUp = false;
                if (_innerTextBox.SelectionLength == 0 && !string.IsNullOrEmpty(_innerTextBox.Text))
                {
                    _innerTextBox.SelectAll();
                }
            }
        };
        _innerTextBox.Leave += (_, _) =>
        {
            _isFocused = false;
            _selectAllOnMouseUp = false;
            HandleBlur();
            Invalidate();
        };
        _innerTextBox.KeyPress += InnerTextBox_KeyPress;
        _innerTextBox.TextChanged += InnerTextBox_TextChanged;

        Controls.Add(_lblTitle);
        Controls.Add(_innerTextBox);
        Controls.Add(_eyeToggle);
        Controls.Add(_lblError);
        LayoutInnerControls();
    }

    public new event EventHandler? TextChanged;

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ShowLabel
    {
        get => _showLabel;
        set { _showLabel = value; _lblTitle.Visible = value; LayoutInnerControls(); Invalidate(); }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string LabelText
    {
        get => _lblTitle.Text;
        set => _lblTitle.Text = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string PlaceholderText
    {
        get => _innerTextBox.PlaceholderText;
        set => _innerTextBox.PlaceholderText = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    [AllowNull]
    public override string Text
    {
        get => _innerTextBox.Text;
        set => _innerTextBox.Text = value ?? string.Empty;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Font InputFont
    {
        get => _innerTextBox.Font;
        set { _innerTextBox.Font = value; LayoutInnerControls(); }
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool UseSystemPasswordChar
    {
        get => _innerTextBox.PasswordChar != '\0';
        set { _innerTextBox.PasswordChar = value ? '\u2022' : '\0'; _eyeToggle.Invalidate(); }
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ShowPasswordToggle
    {
        get => _showPasswordToggle;
        set { _showPasswordToggle = value; _eyeToggle.Visible = value; LayoutInnerControls(); }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public InputLeadingIcon LeadingIcon
    {
        get => _leadingIcon;
        set { _leadingIcon = value; LayoutInnerControls(); Invalidate(); }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color BoxFillColor
    {
        get => _boxFillColor;
        set { _boxFillColor = value; _innerTextBox.BackColor = value; Invalidate(); }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color DefaultBorderColor
    {
        get => _defaultBorderColor;
        set { _defaultBorderColor = value; Invalidate(); }
    }

    [Category("Layout")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int BoxHeight
    {
        get => _boxHeight;
        set { _boxHeight = Math.Max(32, value); LayoutInnerControls(); Invalidate(); }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string ErrorMessage
    {
        get => _errorMessage;
        set
        {
            _errorMessage = value ?? string.Empty;
            _lblError.Text = _errorMessage;
            _lblError.Visible = !string.IsNullOrWhiteSpace(_errorMessage);
            Invalidate();
        }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0, value); Invalidate(); }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public AppInputMode InputMode
    {
        get => _inputMode;
        set => _inputMode = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int DecimalPlaces
    {
        get => _decimalPlaces;
        set => _decimalPlaces = Math.Clamp(value, 0, 6);
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool SelectAllOnFocus
    {
        get => _selectAllOnFocus;
        set => _selectAllOnFocus = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool RestoreDefaultOnBlur
    {
        get => _restoreDefaultOnBlur;
        set => _restoreDefaultOnBlur = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string DefaultValue
    {
        get => _defaultValue;
        set => _defaultValue = value ?? string.Empty;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool IsRequired
    {
        get => _isRequired;
        set => _isRequired = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public decimal? MinValue
    {
        get => _minValue;
        set => _minValue = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public decimal? MaxValue
    {
        get => _maxValue;
        set => _maxValue = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ValidateOnBlur
    {
        get => _validateOnBlur;
        set => _validateOnBlur = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int MaxLength
    {
        get => _innerTextBox.MaxLength;
        set => _innerTextBox.MaxLength = value;
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ReadOnly
    {
        get => _innerTextBox.ReadOnly;
        set => _innerTextBox.ReadOnly = value;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string, string?>? CustomValidator
    {
        get => _customValidator;
        set => _customValidator = value;
    }

    /// <summary>What a screen reader says for this field, when there is no label above it.</summary>
    public void SetAccessibleName(string name)
    {
        AccessibleName = name;
        _innerTextBox.AccessibleName = name;
    }

    public void SetTextAndDefault(string? value)
    {
        string normalized = value ?? string.Empty;
        _defaultValue = normalized;
        _isSanitizing = true;
        try
        {
            _innerTextBox.Text = normalized;
        }
        finally
        {
            _isSanitizing = false;
        }
        ErrorMessage = string.Empty;
    }

    public new bool Validate()
    {
        string fieldName = string.IsNullOrWhiteSpace(_lblTitle.Text) ? "Field" : _lblTitle.Text.TrimEnd(' ', '*');
        string? error = _customValidator is not null
            ? _customValidator(_innerTextBox.Text)
            : ValidateByMode(fieldName);

        ErrorMessage = error ?? string.Empty;
        return error is null;
    }

    private bool IsNumericMode =>
        _inputMode is AppInputMode.Integer or AppInputMode.Decimal or AppInputMode.Money or AppInputMode.Percentage;

    private bool AllowDecimalMode =>
        _inputMode is AppInputMode.Decimal or AppInputMode.Money or AppInputMode.Percentage;

    private int EffectiveMaxDecimals => _inputMode switch
    {
        AppInputMode.Integer => 0,
        AppInputMode.Money => 2,
        AppInputMode.Percentage => 2,
        AppInputMode.Decimal => _decimalPlaces,
        _ => 0
    };

    private string? ValidateByMode(string fieldName)
    {
        switch (_inputMode)
        {
            case AppInputMode.Integer:
                int intMin = _minValue.HasValue ? (int)_minValue.Value : int.MinValue;
                int intMax = _maxValue.HasValue ? (int)_maxValue.Value : int.MaxValue;
                return FieldValidationRules.ValidateInteger(_innerTextBox.Text, fieldName, intMin, intMax, _isRequired, out _);
            case AppInputMode.Decimal:
                decimal decMin = _minValue ?? decimal.MinValue;
                decimal decMax = _maxValue ?? decimal.MaxValue;
                return FieldValidationRules.ValidateDecimal(_innerTextBox.Text, fieldName, decMin, decMax, EffectiveMaxDecimals, _isRequired, out _);
            case AppInputMode.Money:
                decimal moneyMin = _minValue ?? 0m;
                decimal moneyMax = _maxValue ?? PayrollConfigValidator.MaxMoneyValue;
                return FieldValidationRules.ValidateMoney(_innerTextBox.Text, fieldName, moneyMin, moneyMax, _isRequired, out _);
            case AppInputMode.Percentage:
                return FieldValidationRules.ValidatePercentage(_innerTextBox.Text, fieldName, _isRequired, out _);
            case AppInputMode.Time24h:
                return FieldValidationRules.ValidateTime24h(_innerTextBox.Text, fieldName, _isRequired, out _);
            case AppInputMode.Email:
                return FieldValidationRules.ValidateEmail(_innerTextBox.Text, _isRequired);
            case AppInputMode.Phone:
                return FieldValidationRules.ValidatePhone(_innerTextBox.Text, fieldName, _isRequired, MaxLength > 0 ? MaxLength : 25);
            case AppInputMode.EmployeeCode:
                return FieldValidationRules.ValidateEmployeeCode(_innerTextBox.Text, fieldName, _isRequired, MaxLength > 0 ? MaxLength : 50);
            default:
                int maxLen = MaxLength > 0 ? MaxLength : 255;
                return FieldValidationRules.ValidateText(_innerTextBox.Text, fieldName, _isRequired, minLength: 1, maxLength: maxLen);
        }
    }

    private void InnerTextBox_KeyPress(object? sender, KeyPressEventArgs e)
    {
        if (!IsNumericMode || char.IsControl(e.KeyChar))
        {
            return;
        }

        if (char.IsDigit(e.KeyChar))
        {
            return;
        }

        if (e.KeyChar == '.' && AllowDecimalMode && EffectiveMaxDecimals > 0)
        {
            if (!_innerTextBox.Text.Contains('.') || _innerTextBox.SelectedText.Contains('.'))
            {
                return;
            }
        }

        if (e.KeyChar == '-' && _minValue.HasValue && _minValue.Value < 0m)
        {
            if (_innerTextBox.SelectionStart == 0 && (!_innerTextBox.Text.Contains('-') || _innerTextBox.SelectedText.Contains('-')))
            {
                return;
            }
        }

        e.Handled = true;
    }

    private void InnerTextBox_TextChanged(object? sender, EventArgs e)
    {
        if (_isSanitizing)
        {
            return;
        }

        if (IsNumericMode)
        {
            bool allowNeg = _minValue.HasValue && _minValue.Value < 0m;
            string current = _innerTextBox.Text;
            string sanitized = FieldValidationRules.SanitizeNumericInput(current, AllowDecimalMode, EffectiveMaxDecimals, allowNeg);
            if (!string.Equals(current, sanitized, StringComparison.Ordinal))
            {
                int selStart = _innerTextBox.SelectionStart;
                int delta = current.Length - sanitized.Length;
                _isSanitizing = true;
                try
                {
                    _innerTextBox.Text = sanitized;
                    _innerTextBox.SelectionStart = Math.Clamp(selStart - delta, 0, sanitized.Length);
                }
                finally
                {
                    _isSanitizing = false;
                }
            }
        }

        if (HasError)
        {
            ErrorMessage = string.Empty;
        }

        TextChanged?.Invoke(this, e);
    }

    private void HandleBlur()
    {
        if (string.IsNullOrWhiteSpace(_innerTextBox.Text))
        {
            if (_restoreDefaultOnBlur)
            {
                _isSanitizing = true;
                try
                {
                    _innerTextBox.Text = _defaultValue;
                }
                finally
                {
                    _isSanitizing = false;
                }
                ErrorMessage = string.Empty;
                return;
            }

            if (_isRequired)
            {
                Validate();
            }
            return;
        }

        if (_validateOnBlur && (_customValidator is not null || _inputMode != AppInputMode.Text || _isRequired || _minValue.HasValue || _maxValue.HasValue))
        {
            Validate();
        }
    }

    private int BoxTop => _showLabel ? 20 : 0;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutInnerControls();
    }

    private void LayoutInnerControls()
    {
        if (_innerTextBox is null || _lblError is null || _eyeToggle is null)
        {
            return;
        }

        int top = BoxTop;
        int leftPad = _leadingIcon == InputLeadingIcon.None ? 18 : 54;
        int rightPad = _showPasswordToggle ? 52 : 18;

        int tbHeight = _innerTextBox.PreferredHeight;
        _innerTextBox.Location = new Point(leftPad, top + Math.Max(4, (_boxHeight - tbHeight) / 2));
        _innerTextBox.Width = Math.Max(40, Width - leftPad - rightPad);

        _eyeToggle.Location = new Point(Width - 42, top + (_boxHeight - _eyeToggle.Height) / 2);
        _lblError.MaximumSize = new Size(Math.Max(100, Width), 0);
        _lblError.Location = new Point(0, top + _boxHeight + 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var boxRect = new Rectangle(1, BoxTop + 1, Width - 3, _boxHeight - 3);
        if (boxRect.Width <= 0 || boxRect.Height <= 0)
        {
            return;
        }

        Color borderColor = HasError
            ? AppTheme.Colors.ErrorBorder
            : (_isFocused ? AppTheme.Colors.PrimaryFocus : _defaultBorderColor);
        float borderWidth = _isFocused && !HasError ? 2f : 1f;

        using var path = AppTheme.CreateRoundedRectPath(boxRect, _cornerRadius);
        using var fillBrush = new SolidBrush(_boxFillColor);
        e.Graphics.FillPath(fillBrush, path);

        using var pen = new Pen(borderColor, borderWidth);
        e.Graphics.DrawPath(pen, path);

        if (_leadingIcon != InputLeadingIcon.None)
        {
            PaintLeadingIcon(e.Graphics, boxRect);
        }
    }

    private void PaintLeadingIcon(Graphics g, Rectangle boxRect)
    {
        using var pen = new Pen(Color.FromArgb(82, 101, 117), 1.6f);
        int cx = 20;
        int cy = boxRect.Y + (boxRect.Height - 16) / 2;

        if (_leadingIcon == InputLeadingIcon.Email)
        {
            var env = new Rectangle(cx, cy + 2, 18, 13);
            g.DrawRectangle(pen, env);
            g.DrawLine(pen, env.Left, env.Top + 1, env.Left + 9, env.Top + 8);
            g.DrawLine(pen, env.Right, env.Top + 1, env.Left + 9, env.Top + 8);
        }
        else if (_leadingIcon == InputLeadingIcon.Lock)
        {
            g.DrawArc(pen, cx + 4, cy, 10, 10, 180, 180);
            g.DrawRectangle(pen, cx + 2, cy + 6, 14, 10);
        }
    }

    private void EyeToggle_Paint(object? sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(82, 101, 117), 1.6f);
        int cx = 6;
        int cy = 9;
        e.Graphics.DrawArc(pen, cx, cy, 20, 14, 190, 160);
        e.Graphics.DrawArc(pen, cx, cy, 20, 14, 10, 160);
        e.Graphics.DrawEllipse(pen, cx + 7, cy + 4, 6, 6);

        if (UseSystemPasswordChar)
        {
            e.Graphics.DrawLine(pen, cx + 2, cy + 13, cx + 18, cy + 1);
        }
    }
}
