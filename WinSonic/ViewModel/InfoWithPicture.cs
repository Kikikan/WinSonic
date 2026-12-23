using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using WinSonic.Model.Api;

namespace WinSonic.ViewModel
{
    public partial class InfoWithPicture : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        public ApiObject ApiObject { get; set; }
        public Uri? IconUri { get; set; }
        private ImageSource? _image;
        /// <summary>
        /// The picture at <see cref="IconUri"/>, for lists and for the album's page, which has it at once because the list
        /// already loaded it. A smaller version can be set instead.
        /// </summary>
        public ImageSource? ListImage { get => _image ??= CreateImage(IconUri); set => _image = value; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        private bool _isFavourite;
        public bool IsFavourite { get => _isFavourite; set { _isFavourite = value; OnPropertyChanged(nameof(IsFavourite)); } }
        public Type DetailsType { get; set; }
        public string Key { get; set; }
        public Uri? BackIconUri { get; set; }
        public InfoWithPicture(ApiObject apiObject, Uri? iconUri, string title, string subtitle, bool isFavourite, Type detailsType, string key)
        {
            ApiObject = apiObject;
            IconUri = iconUri;
            Title = title;
            Subtitle = subtitle;
            IsFavourite = isFavourite;
            DetailsType = detailsType;
            Key = key;
        }
        public InfoWithPicture(ApiObject apiObject, Uri iconUri, string title, string subtitle, bool isFavourite, Type detailsType, string key, Uri? backIconUri) : this(apiObject, iconUri, title, subtitle, isFavourite, detailsType, key)
        {
            BackIconUri = backIconUri;
        }

        /// <summary>A picture in the largest size that pages show it in, which is on the album's page.</summary>
        public static ImageSource? CreateImage(Uri? uri) => uri == null ? null
            : new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 300, UriSource = uri };

        public override string ToString()
        {
            return $"InfoWithPicture - {Title} : {Subtitle}";
        }
    }

    public partial class InfoWithPictureGroup(string groupName) : List<InfoWithPicture>()
    {
        public string GroupName { get; set; } = groupName;
        public override string ToString()
        {
            return $"InfoWithPictureGroup - {GroupName}";
        }
    }
}
