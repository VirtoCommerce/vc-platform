angular.module('platformWebApp')
// Curated 64-color palette for per-widget color markers.
// Golden-angle hue distribution (deterministic), cycling 3 lightness/saturation
// bands tuned for white card surfaces. Same widget id -> same color, always.
.constant('platformWebApp.widgetColorPalette', (function () {
    // Perceptually-uniform OKLCH palette for module color markers (UX best practice for panels):
    //  - hue spread (golden-ratio low-discrepancy) over the wheel EXCLUDING reserved status arcs
    //    (amber ~35deg and green ~140deg) so a module bar never reads as a warning/success color;
    //  - CONSTANT chroma -> every bar has the same perceived vividness (consistent visual weight);
    //  - lightness varied on an independent low-discrepancy sequence to separate close hues.
    // OKLCH keeps perceived lightness/saturation equal across hues (no muddy colors, unlike HSL).
    var reserved = [[25, 60], [110, 155]];  // amber/warning + green/success hue zones (degrees)
    var segments = [], start = 0, span = 0, r, s;
    for (r = 0; r < reserved.length; r++) { segments.push([start, reserved[r][0]]); start = reserved[r][1]; }
    segments.push([start, 360]);
    for (s = 0; s < segments.length; s++) { span += segments[s][1] - segments[s][0]; }
    function allowedHue(t) {
        var x = t * span;
        for (var k = 0; k < segments.length; k++) {
            var len = segments[k][1] - segments[k][0];
            if (x <= len) { return segments[k][0] + x; }
            x -= len;
        }
        return 360;
    }
    function frac(v) { return v - Math.floor(v); }
    var palette = [];
    for (var i = 0; i < 64; i++) {
        var hue = allowedHue(frac(i * 0.6180339887));
        var lightness = Math.round((0.50 + frac(i * 0.7548776662) * 0.16) * 100); // 50..66%
        palette.push('oklch(' + lightness + '% 0.13 ' + hue.toFixed(1) + ')');
    }
    return palette;
})())
.factory('platformWebApp.widgetService', function () {

    var retVal = {
        widgetsMap: [],
        registerWidget: function (widget, containerName) {
            if (!this.widgetsMap[containerName]) {
                this.widgetsMap[containerName] = [];
            }
            // Registering the same widget twice in one container is always a mistake, but modules
            // do it by accident: several register from a 'loginStatusChanged' handler, so every
            // sign-in in the same tab appended another copy and nothing ever removed them.
            // Duplicates are worse than merely redundant. vaWidgetContainer.getKey() derives a
            // widget's stored gridster row/col from controller + template + group, so every copy
            // resolves to the same $localStorage key and claims the same cell - and gridster then
            // pushes them apart forever, one row per digest, until $digest gives up. Dedupe on the
            // same identity getKey() uses, so two widgets that would fight over a cell can't both
            // be registered. Registering one widget in several containers stays supported.
            var isDuplicate = _.any(this.widgetsMap[containerName], function (x) {
                return x.controller === widget.controller && x.template === widget.template;
            });
            if (isDuplicate) {
                return;
            }
            // The shared operations widget opens a blade that reads api/platform/changelog/v2/search,
            // which needs platform:changelog:read. Modules (orders, quotes, subscriptions) register it
            // without a permission, so require it here: without it the blade only gets 403s.
            if (widget.controller === 'platformWebApp.changeLog.operationsWidgetController' && !widget.permission) {
                widget.permission = 'platform:changelog:read';
            }
            this.widgetsMap[containerName].push(widget);
        },
        unregisterWidget: function (widget, containerName) {
            if (this.widgetsMap[containerName]) {
                var index = this. widgetsMap[containerName].indexOf(widget);
                if (index !== -1) {
                    this.widgetsMap[containerName].splice(index, 1);
                }
            }
        },
        getWidgets: function (containerName) {
            return this.widgetsMap[containerName] || [];
        },
        clearWidgets: function (containerName) {
            this.widgetsMap[containerName] = [];
        }
    };
    return retVal;
})
.directive('vaWidgetContainer', ['$compile', '$localStorage', 'platformWebApp.widgetService', 'platformWebApp.widgetColorPalette', 'gridsterConfig', function ($compile, $localStorage, widgetService, widgetColorPalette, gridsterConfig) {
    return {
        restrict: 'E',
        replace: true,
        templateUrl: '$(Platform)/Scripts/app/navigation/widget/widgetContainer.tpl.html',
        scope: {
            data: '=?',
            gridsterOpts: '=?',
            group: '@',
            blade: '='
        },
        link: function (scope, element, attr) {
            if (!scope.gridsterOpts) { scope.gridsterOpts = {}; }
            scope.$storage = $localStorage;

            scope.getKey = function (prefix, widget) {
                return (prefix + widget.controller + widget.template + scope.group).hashCode();
            }

            function resetInvalidStoredPosition(widget) {
                var columns = scope.gridsterOpts.columns || gridsterConfig.columns;
                var maxRows = scope.gridsterOpts.maxRows || gridsterConfig.maxRows;
                var sizeX = (widget.size && widget.size[0]) || gridsterConfig.defaultSizeX;
                var sizeY = (widget.size && widget.size[1]) || gridsterConfig.defaultSizeY;
                var rowKey = scope.getKey('row', widget);
                var colKey = scope.getKey('col', widget);
                var row = scope.$storage[rowKey];
                var col = scope.$storage[colKey];
                
                if (angular.isDefined(row) || angular.isDefined(col)) {
                    var valid = angular.isNumber(row) && angular.isNumber(col) &&
                        row >= 0 && col >= 0 && row + sizeY <= maxRows && col + sizeX <= columns;
                    
                    if (!valid) {
                        delete scope.$storage[rowKey];
                        delete scope.$storage[colKey];
                    }
                }
            }

            var renderedWidgetsKey = null;
            function refreshWidgets() {
                var groupWidgets = _.filter(widgetService.widgetsMap[scope.group], function (w) { return !angular.isFunction(w.isVisible) || w.isVisible(scope.blade); });
                
                // re-render only when the set of visible widgets actually changed
                var widgetsKey = _.map(groupWidgets, function (w) { return w.controller + w.template; }).join('|');
                if (widgetsKey === renderedWidgetsKey) {
                    return;
                }
                
                renderedWidgetsKey = widgetsKey;
                
                scope.widgets = angular.copy(groupWidgets);
                angular.forEach(scope.widgets, function (w) {
                    w.blade = scope.blade;
                    w.widgetsInContainer = scope.widgets;
                    resetInvalidStoredPosition(w);
                });
            }

            scope.$watch('gridsterOpts', refreshWidgets, true);
            scope.$on('loginStatusChanged', refreshWidgets);

            // Gridster starts a drag on every touchstart inside a widget and cancels the event, so on touch
            // screens a tap on a widget's icon or text never becomes a click. Rearranging widgets is a mouse
            // feature: switch dragging off when touch is the primary input, and in the small-screen layout,
            // where widgets are stacked in one column.
            var touchQuery = window.matchMedia ? window.matchMedia('(pointer: coarse)') : null;
            var narrowQuery = window.matchMedia ? window.matchMedia('(max-width: 767px)') : null;
            // gridster gets its own options object: gridsterOpts is usually a template literal that Angular
            // re-creates on each digest, so a setting added to it directly would be thrown away
            scope.gridsterOptions = {};
            function updateDragging() {
                var touchPrimary = !!(touchQuery && touchQuery.matches);
                var stackedLayout = !!(narrowQuery && narrowQuery.matches);
                var draggable = angular.extend({}, scope.gridsterOpts && scope.gridsterOpts.draggable);
                // always explicit: angular-gridster deep-merges the options, so a missing value would keep an earlier false
                draggable.enabled = !(touchPrimary || stackedLayout) && draggable.enabled !== false;
                var options = angular.extend({}, scope.gridsterOpts, { draggable: draggable });
                if (!angular.equals(options, scope.gridsterOptions)) {
                    scope.gridsterOptions = options;
                }
            }
            scope.$watch('gridsterOpts', updateDragging, true);
            function onMediaChange() {
                scope.$applyAsync(updateDragging);
            }
            updateDragging();
            angular.forEach([touchQuery, narrowQuery], function (query) {
                if (query && query.addEventListener) {
                    query.addEventListener('change', onMediaChange);
                }
            });
            var offThemeChanged = scope.$on('platformWebApp.themeChanged', updateDragging);
            scope.$on('$destroy', function () {
                offThemeChanged();
                angular.forEach([touchQuery, narrowQuery], function (query) {
                    if (query && query.removeEventListener) {
                        query.removeEventListener('change', onMediaChange);
                    }
                });
            });

            // Deterministic color marker grouped by MODULE, so all widgets from the same
            // module share one color. The module is the controller prefix up to the
            // "*Module" segment, e.g.
            //   virtoCommerce.pricingModule.pricesWidgetController       -> virtoCommerce.pricingModule
            //   virtoCommerce.orderModule.dashboard.statisticsWidgetCtrl -> virtoCommerce.orderModule
            // Controllers without a "*Module" segment (e.g. platformWebApp.*) fall back to
            // their first namespace segment.
            scope.getWidgetColor = function (widget) {
                var controller = widget.controller || '';
                var match = controller.match(/^(.*?Module)\b/);
                var key = match ? match[1] : controller.split('.')[0];
                return widgetColorPalette[Math.abs((key || '').hashCode()) % widgetColorPalette.length];
            }
        }
    }
}])
.directive('vaWidget', ['$compile', 'platformWebApp.widgetService', 'platformWebApp.authService', function ($compile, widgetService, authService) {
    return {
        link: function (scope, element, attr) {

            if (!scope.widget.permission || authService.checkPermission(scope.widget.permission)) {
                element.attr('ng-controller', scope.widget.controller);
                element.attr('ng-model', 'widget');
                element.removeAttr("va-widget");
                $compile(element)(scope);
            }

        }
    }
}]);
