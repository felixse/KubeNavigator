using System;
using KubeNavigator.ViewModels.Resources;

namespace KubeNavigator.ViewModels.Tables;

public sealed record TableColumnViewModel(
    string Header,
    Func<object, object?> ValueAccessor,
    ResourceColumnType ColumnType = ResourceColumnType.Text
);
