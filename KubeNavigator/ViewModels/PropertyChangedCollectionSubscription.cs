using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace KubeNavigator.ViewModels;

internal sealed class PropertyChangedCollectionSubscription<T> : IDisposable where T : INotifyPropertyChanged
{
    private readonly ObservableCollection<T> _items;
    private readonly PropertyChangedEventHandler _handler;
    private readonly HashSet<T> _subscribed = [];

    public PropertyChangedCollectionSubscription(ObservableCollection<T> items, PropertyChangedEventHandler handler)
    {
        _items = items;
        _handler = handler;
        _items.CollectionChanged += OnCollectionChanged;
        SyncItems();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            SyncItems();
            return;
        }

        if (e.OldItems is not null)
        {
            foreach (T item in e.OldItems)
            {
                Unsubscribe(item);
            }
        }
        if (e.NewItems is not null)
        {
            foreach (T item in e.NewItems)
            {
                Subscribe(item);
            }
        }
    }

    private void SyncItems()
    {
        var current = new HashSet<T>(_items);
        foreach (var item in _subscribed)
        {
            if (!current.Contains(item))
            {
                item.PropertyChanged -= _handler;
            }
        }
        _subscribed.RemoveWhere(item => !current.Contains(item));
        foreach (var item in current)
        {
            Subscribe(item);
        }
    }

    private void Subscribe(T item)
    {
        if (_subscribed.Add(item))
        {
            item.PropertyChanged += _handler;
        }
    }

    private void Unsubscribe(T item)
    {
        if (_subscribed.Remove(item))
        {
            item.PropertyChanged -= _handler;
        }
    }

    public void Dispose()
    {
        _items.CollectionChanged -= OnCollectionChanged;
        foreach (var item in _subscribed)
        {
            item.PropertyChanged -= _handler;
        }
        _subscribed.Clear();
    }
}
