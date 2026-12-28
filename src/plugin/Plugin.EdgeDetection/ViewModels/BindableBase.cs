using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Plugin.EdgeDetection.ViewModels
{
    public abstract class BindableBase : ObservableObject
    {
        //public event PropertyChangedEventHandler PropertyChanged;

        //protected bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string propertyName = null)
        //{
        //    if (Equals(storage, value)) return false;
        //    storage = value;
        //    OnPropertyChanged(propertyName);
        //    return true;
        //}

        //protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        //{
        //    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        //}
    }
}

