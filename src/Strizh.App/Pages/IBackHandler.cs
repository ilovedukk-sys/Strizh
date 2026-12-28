namespace Strizh.App
{
    /// <summary>Страница, у которой кнопка «назад» сначала закрывает что-то своё.</summary>
    internal interface IBackHandler
    {
        /// <returns>true — нажатие уже обработано, со страницы уходить не нужно.</returns>
        bool OnBack();
    }
}
