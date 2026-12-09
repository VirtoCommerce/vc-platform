// What the signed-in user may do with a user's account and roles, as the platform checks it on save
// (GET api/platform/security/usermanagementoptions, platform:security:read). Without the answer everything is offered:
// the platform still refuses what is not allowed.
angular.module('platformWebApp')
    .factory('platformWebApp.userManagementOptions', ['$http', function ($http) {
        var allowAll = { canManage: true, managementDenialReasons: [], assignableRoleNames: null };

        // userId: none for a new user; accountType: the type the editor gives the user, none to keep the stored one;
        // includeRoles: false when only canManage is needed
        function load(userId, accountType, includeRoles) {
            var params = {};
            if (includeRoles === false) {
                params.includeRoles = false;
            }
            if (userId) {
                params.userId = userId;
            }
            if (accountType) {
                params.accountType = accountType;
            }

            return $http.get('api/platform/security/usermanagementoptions', { params: params })
                .then(function (response) { return response.data; })
                .catch(function () { return allowAll; });
        }

        // Whether the options allow the role; null assignableRoleNames allow every role
        function isAssignable(options, roleName) {
            if (!options || !options.assignableRoleNames) {
                return true;
            }

            var name = (roleName || '').toLowerCase();
            return _.any(options.assignableRoleNames, function (x) { return (x || '').toLowerCase() === name; });
        }

        return {
            load: load,
            isAssignable: isAssignable
        };
    }]);
