# Example — Tabular Nums & Safe Surface Token

```xml
<Border Background="{ThemeResource Brush.Surface.L2}"
        BorderBrush="{ThemeResource Brush.Border.Hairline}"
        BorderThickness="1"
        CornerRadius="{ThemeResource Radius.MD}">
    <TextBlock Text="{x:Bind FormattedBalance}"
               Typography.NumeralAlignment="Tabular"
               Typography.NumeralStyle="Lining"
               Foreground="{ThemeResource Brush.Text.Primary}" />
</Border>
```
