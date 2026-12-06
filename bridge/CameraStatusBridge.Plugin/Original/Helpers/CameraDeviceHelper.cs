using Windows.Devices.Enumeration;

namespace CameraActivityMonitor.Helpers;

public static class CameraDeviceHelper
{
    public static async Task<IReadOnlyList<DeviceInformation>> GetAllCamerasAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return devices;
    }
}
