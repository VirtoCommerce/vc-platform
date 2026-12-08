// The account types and statuses users may have, with their names in the signed-in user's language, and the account
// types the signed-in user may create users of (GET api/platform/security/accountoptions, platform:security:read).
// The user editors take them from here and not from settings, which need the settings permissions.
angular.module('platformWebApp')
    .factory('platformWebApp.accountOptions', ['$http', 'platformWebApp.i18n', function ($http, i18n) {
        function load() {
            return $http.get('api/platform/security/accountoptions', { params: { languageCode: i18n.getLanguage() } })
                .then(function (response) { return response.data; })
                .catch(function () { return null; });
        }

        return {
            load: load
        };
    }]);
