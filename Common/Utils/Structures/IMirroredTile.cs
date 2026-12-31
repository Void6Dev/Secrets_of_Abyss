namespace SoADev.Common.Utils
{
    // Тайл, у которого в кадре записана сторона: в отражённой постройке мало переставить столбцы, нужен другой стиль
    public interface IMirroredTile
    {
        short MirrorFrameX(short frameX);
    }
}
