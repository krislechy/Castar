namespace Castar.Logger
{
    public interface ICLogger
    {
        void Log<T>(string message, TypeLog type) where T : class;
    }
}
