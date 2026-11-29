# Результаты проверки версии 0.7

Дата запуска: 17 ноября 2026 года. Windows x64, SDK .NET 9.0.317, NUnit 3.14.0.

Сборка Release: 0 ошибок, 0 предупреждений.

Автоматические тесты: всего 22, успешно 22, ошибок 0.

| Тестовый случай | Результат |
|---|---|
| ActiveTicketCanChangeSeatAndClass | Passed |
| IssueRegisterPersistAndList | Passed |
| CancelledTicketCannotRegisterOrBeCancelledAgain | Passed |
| FlightAndPassengerCrudWorksAndPersists | Passed |
| CorruptStorageIsNotSilentlyReset | Passed |
| InvalidRouteDatesAndReferencesAreRejected | Passed |
| AfterDepartureIssueRegisterAndCancelAreRejected | Passed |
| CancellationInvalidatesBoardingPassAndFreesSeat | Passed |
| DuplicateRegistrationIsRejected | Passed |
| TicketCannotChangeToOccupiedSeat | Passed |
| CancelledFlightCannotSellOrRegister | Passed |
| OnePassengerCannotBuyTwoActiveTicketsOnSameFlight | Passed |
| RegisteredTicketCannotChange | Passed |
| OccupiedSeatIsRejectedWithoutChangingFile | Passed |
| DuplicatePassportAndDeletionOfReferencedPassengerAreRejected | Passed |
| AirplaneCrudAndCapacityConstraints | Passed |
| InvalidSeatIsRejected(-1) | Passed |
| InvalidSeatIsRejected(121) | Passed |
| OverlappingFlightRejectedButBoundaryIsAvailable | Passed |
| InvalidSeatIsRejected(0) | Passed |
| FlightWithTicketsCannotBeDeletedOrRescheduled | Passed |
| WrongPassportDoesNotRegisterOrChangeTicket | Passed |

Воспроизводимый машинный отчёт: `artifacts/test-results/tests.trx` после запуска тестов. В Git сохранён этот текстовый итог; служебные файлы среды тестирования исключены.

Веб-версия: 20 из 20 HTTP-проверок пройдены; проверены страницы, оформление, защита форм, неверный документ, регистрация, талон, отмена и перезапуск сервера. Протокол: `artifacts/web-tests.json`.

Браузер: основной сценарий оформления и регистрации выполнен через формы; неверный документ отклонён, ошибок страницы нет. На ширине 390 пикселей нет горизонтального переполнения документа. Снимки: `artifacts/web-screens`. Веб-тесты используют отдельные данные и не меняют рабочий JSON.

Бизнес-логика Airport.Core при переносе интерфейса не изменена. Итоговый запуск веб-версии подтвердил прохождение всех 22 NUnit-тестов. Начальная ограниченная среда запрещала соединения с localhost; веб-проверки выполнены обычным локальным запуском вне этого ограничения.

## Проверка разграничения доступа

Последний запуск: 136 HTTP-проверок входа, пяти ролей, прямых запрещённых POST-запросов, подмены раздела, скачивания талона и перезапуска сервера. Добавлено 7 NUnit-тестов справочников и ТО; всего 29. Итоговые результаты находятся в artifacts/test-results/role-core-tests.trx и artifacts/web-tests.json. Проверка браузера охватывает пять учётных записей и отсутствие чужих кнопок.
