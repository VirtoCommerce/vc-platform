angular.module('platformWebApp')
    .controller('platformWebApp.accountRolesController', ['$scope', 'platformWebApp.bladeNavigationService', 'platformWebApp.dialogService', 'platformWebApp.roles', 'platformWebApp.userManagementOptions', function ($scope, bladeNavigationService, dialogService, roles, userManagementOptions) {
        var blade = $scope.blade;
        blade.headIcon = 'fas fa-key';

        function initializeBlade(data) {
            blade.data = data;
            userManagementOptions.load(data.id, data.userType).then(function (options) {
                roles.search({ take: 10000 }, function (result) {
                    var allRoles = angular.copy(result.results);
                    // only the roles the signed-in user may assign to this account
                    blade.currentEntities = _.filter(allRoles, function (x) {
                        return _.all(data.roles, function (curr) { return curr.id !== x.id; }) &&
                            userManagementOptions.isAssignable(options, x.name);
                    });
                    blade.isLoading = false;
                });
            });
        }

        $scope.cancelChanges = function () {
            $scope.bladeClose();
        };

        $scope.isValid = function () {
            return _.any(blade.currentEntities, function (x) { return x.$selected; });
        };

        $scope.saveChanges = function () {
            blade.data.roles = _.union(blade.data.roles, _.where(blade.currentEntities, { $selected: true }));
            $scope.bladeClose();
        };

        $scope.$watch('blade.parentBlade.currentEntity', initializeBlade);

        // on load:
        // $scope.$watch('blade.parentBlade.currentEntity' gets fired
    }]);
